// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography.X509Certificates;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Npgsql;
using Station.Local;
using static Store;

static class ReleaseRoutes
{
    public static void Map(WebApplication app, NpgsqlDataSource db)
    {
        app.MapGet("/node/{id:guid}/rollout", async (HttpContext context, Guid id) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var credential = ProcessRoutes.NodeToken(context);
            if (credential == null) return Results.Unauthorized();
            await using var connection = await db.OpenConnectionAsync();
            if ((await Query(connection, "SELECT 1 FROM station_node_credential WHERE server_id=@p0 AND token_hash=@p1", id, Digest(credential))).Count == 0)
                return Results.Unauthorized();
            await using var tx=await connection.BeginTransactionAsync();
            await PluginPolicy.Prepare(connection,id,Digest(credential));
            var task = (await Query(connection, """
                WITH delivery AS (
                    UPDATE station_rollout r SET delivered_at=coalesce(r.delivered_at,now())
                    FROM station_node_credential n WHERE r.server_id=@p0 AND n.server_id=r.server_id AND n.token_hash=@p1
                      AND NOT EXISTS (SELECT 1 FROM station_server s JOIN station_plugin_requirement q ON s.id=q.server_id
                        WHERE s.id=r.server_id AND q.release_id=r.release_id AND
                        (s.retired_at IS NOT NULL OR s.center_locked OR s.maintenance OR s.process_owner IS DISTINCT FROM 'managed'
                         OR q.verified IS NOT NULL AND r.status IN ('queued','waiting_stop')))
                      AND r.status NOT IN ('cancelled','paused') RETURNING r.revision,r.action,r.release_id
                ) SELECT d.revision,d.action,u.content,u.manifest FROM delivery d JOIN station_release u ON u.id=d.release_id
                """, id,Digest(credential))).SingleOrDefault();
            await tx.CommitAsync();
            return task == null ? Results.NoContent() : Results.Ok(task);
        });
        app.MapPost("/node/{id:guid}/rollout", async (HttpContext context, Guid id, JsonElement body) =>
        {
            var credential = ProcessRoutes.NodeToken(context);
            if (credential == null) return Results.Unauthorized();
            if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("revision", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt64(out var revision) ||
                !body.TryGetProperty("status", out var statusField) || statusField.ValueKind != JsonValueKind.String)
                return Results.BadRequest();
            var status = statusField.GetString();
            if (status is not ("waiting_stop" or "invalid_signature" or "installed" or "rolled_back" or "auto_rolled_back" or "no_backup" or "not_installed" or "error"))
                return Results.BadRequest();
            await using var connection = await db.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            var row = (await Query(connection, """
                SELECT r.release_id,r.status FROM station_rollout r JOIN station_node_credential n ON n.server_id=r.server_id
                WHERE r.server_id=@p0 AND n.token_hash=@p1 AND r.revision=@p2 AND r.delivered_at IS NOT NULL
                    AND r.status NOT IN ('cancelled','paused') FOR UPDATE OF r
                """, id, Digest(credential), revision)).SingleOrDefault();
            if (row == null) return Results.StatusCode(403);
            if (!Equals(row["status"], status))
            {
                await Query(connection, "UPDATE station_rollout SET status=@p1,reported_at=now() WHERE server_id=@p0", id, status);
                if(status is "auto_rolled_back" or "no_backup" or "error" or "invalid_signature")
                    await Query(connection,"UPDATE station_plugin_requirement SET verified=NULL WHERE server_id=@p0 AND release_id=@p1",id,row["release_id"]);
                await Audit(connection, id, "node:"+id, "node", "release.result", row["release_id"]?.ToString(),
                    "节点更新回执", row["status"], new { revision, status }, context.Connection.RemoteIpAddress?.ToString());
            }
            await transaction.CommitAsync();
            return Results.NoContent();
        });
    }

    public static async Task<object> Publish(NpgsqlConnection connection, Guid server, Guid actor, string role, string game, JsonElement body, string? ip)
    {
        if (role != "owner") throw new Problem(403, "仅服主可提交已签名插件");
        await RequireReplacementOwnership(connection,server);
        string reason = Input.AuditNote(body);
        byte[] content;
        try { content = Convert.FromBase64String(Input.Text(body, "content", 1400000)); }
        catch (FormatException) { throw new Problem(400, "插件数据编码无效"); }
        if (content.Length < 2 || content[0] != 'M' || content[1] != 'Z') throw new Problem(400, "需要 Windows 插件 DLL");
        var manifest = new ReleaseManifest
        {
            Game = game, Version = Input.Text(body, "version", 64), Signature = Input.Text(body, "signature", 3000),
            Digest = ReleaseManifest.Hash(content), Length = content.Length
        };
        try
        {
            using var file = new PEReader(new MemoryStream(content, writable: false));
            if (!file.HasMetadata) throw new BadImageFormatException();
            var metadata = file.GetMetadataReader();
            if (!metadata.IsAssembly ||
                metadata.GetString(metadata.GetAssemblyDefinition().Name) != Path.GetFileNameWithoutExtension(manifest.FileName()))
                throw new BadImageFormatException();
        }
        catch (BadImageFormatException) { throw new Problem(400, "程序集名称与该服插件不匹配"); }
        var certificatePath = Environment.GetEnvironmentVariable("STATION_RELEASE_PUBLIC_CERT");
        if (string.IsNullOrWhiteSpace(certificatePath)) throw new Problem(409, "中心尚未配置发布公钥");
        using (var certificate = X509CertificateLoader.LoadCertificateFromFile(certificatePath))
        {
            try { if (!manifest.Verify(certificate, content)) throw new Problem(400, "发布签名校验失败"); }
            catch (ArgumentException) { throw new Problem(400, "版本、文件大小或签名无效"); }
            catch (FormatException) { throw new Problem(400, "签名编码无效"); }
        }
        var id = Guid.NewGuid();
        await Query(connection, """
            INSERT INTO station_release(id,server_id,actor,manifest,content) VALUES(@p0,@p1,@p2,@p3::jsonb,@p4)
            """, id, server, actor, JsonSerializer.Serialize(manifest), content);
        var version = await Queue(connection, server, id, "install");
        await Audit(connection, server, actor.ToString(), role, "release.publish", id.ToString(), reason, null,
            new { manifest.Game, manifest.Version, manifest.Digest, version }, ip);
        return new { id, version };
    }

    public static async Task<object> Rollback(NpgsqlConnection connection, Guid server, Guid actor, string role, JsonElement body, string? ip)
    {
        if (role != "owner") throw new Problem(403, "仅服主可安排回滚");
        await RequireReplacementOwnership(connection,server);
        var previous = (await Query(connection, "SELECT release_id,status FROM station_rollout WHERE server_id=@p0", server)).SingleOrDefault()
            ?? throw new Problem(409, "此服没有更新任务");
        var id = (Guid)previous["release_id"]!;
        var reason = Input.AuditNote(body);
        var version = await Queue(connection, server, id, "rollback");
        await Audit(connection, server, actor.ToString(), role, "release.rollback", id.ToString(), reason, previous, new { version }, ip);
        return new { id, version };
    }

    internal static async Task<long> Queue(NpgsqlConnection connection, Guid server, Guid id, string action)
    {
        var row = (await Query(connection, """
            INSERT INTO station_rollout(server_id,release_id,action) VALUES(@p0,@p1,@p2)
            ON CONFLICT(server_id) DO UPDATE SET release_id=excluded.release_id,action=excluded.action,
              revision=station_rollout.revision+1,status='queued',reported_at=NULL,delivered_at=NULL RETURNING revision
            """, server, id, action)).Single();
        return (long)row["revision"]!;
    }

    public static async Task<object> Control(NpgsqlConnection connection,Guid server,Guid actor,string role,JsonElement body,string? ip)
    {
        if(role!="owner")throw new Problem(403,"仅服主可操作更新任务");
        var action=Input.Text(body,"action",12);
        await RequireReplacementOwnership(connection,server,action=="cancel");
        if(!body.TryGetProperty("revision",out var r)||!r.TryGetInt64(out var expected))throw new Problem(400,"缺少更新任务版本");
        var before=(await Query(connection,"""
            SELECT release_id,status,revision,delivered_at FROM station_rollout WHERE server_id=@p0 FOR UPDATE
            """,server)).SingleOrDefault()??throw new Problem(404,"此服没有更新任务");
        if(!Equals(before["revision"],expected))throw new Problem(409,"任务已变更，请刷新");
        var status=(string)before["status"]!;
        var delivered=before["delivered_at"]!=null;
        var next=action switch{
            "pause" when status=="queued"&&!delivered=>"paused",
            "cancel" when !delivered&&status is ("queued" or "paused")=>"cancelled",
            "resume" when status=="paused"&&!delivered=>"queued",
            "retry" when status is ("error" or "invalid_signature" or "auto_rolled_back" or "no_backup" or "not_installed")=>"queued",
            _=>throw new Problem(409,"当前状态无法执行该操作。已下发任务需等待节点回执")
        };
        var changed=(await Query(connection,"""
            UPDATE station_rollout SET revision=revision+1,status=@p1,reported_at=NULL,delivered_at=NULL
            WHERE server_id=@p0 RETURNING revision,status
            """,server,next)).Single();
        await Audit(connection,server,actor.ToString(),role,"release."+action,before["release_id"]?.ToString(),"",before,changed,ip);
        return changed;
    }
    static async Task RequireReplacementOwnership(NpgsqlConnection connection,Guid server,bool cancelling=false)
    {
        var row=(await Query(connection,"SELECT process_owner FROM station_server WHERE id=@p0 FOR UPDATE",server)).Single();
        if((await Query(connection,"""
            SELECT 1 FROM station_server s LEFT JOIN station_plugin_policy p ON p.game=s.game_kind
            LEFT JOIN station_plugin_requirement q ON q.server_id=s.id
            WHERE s.id=@p0 AND ((p.minimum IS NOT NULL AND NOT @p1) OR
              q.target IS NOT NULL AND q.verified IS NULL AND (NOT @p1 OR q.release_id IS NOT NULL))
            """,server,cancelling)).Count>0)throw new Problem(409,"中心正在管理插件版本，请联系中心管理员");
        if(Equals(row["process_owner"],"platform"))throw new Problem(409,"此服由云平台托管，请用平台面板投放插件");
    }}




