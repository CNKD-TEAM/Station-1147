// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using static Store;

static class PlatformRoutes
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/platform/overview", async (HttpContext h, CancellationToken _) =>
        {
            var c = await RequireAdmin(h);
            var site = await SiteSettings.Policy(c);
            var servers = await ServerHealth(c,site.NodeOfflineSeconds,null);
            var totals = (await Query(c, """
                SELECT
                    (SELECT count(*) FROM station_proposal WHERE status='Pending') AS proposals,
                    (SELECT count(*) FROM station_appeal WHERE status='pending') AS appeals
                """)).Single();
            return new { servers, totals };
        });

        app.MapGet("/api/platform/workspaces",ReadWorkspaces);
        app.MapGet("/api/platform/workspaces/{workspace:guid}",ReadWorkspace);

        app.MapGet("/api/platform/alerts",async(HttpContext h)=>{
            var c=await RequireAdmin(h);
            var site=await SiteSettings.Policy(c);
            return Results.Ok(await PlatformAlerts.Active(c,site));
        });

        app.MapPost("/api/platform/servers", async (HttpContext h, JsonElement body) =>
        {
            var c = await RequireAdmin(h);
            var serverId = Input.Id(body, "serverId");
            var name = Input.Text(body, "name", 80);
            var game = Input.Text(body, "game", 20);
            if (game is not ("classified" or "scpsl")) throw new Problem(400, "游戏类型无效");
            var ownerName = Input.Text(body, "ownerName", 80);
            var reason = Input.AuditNote(body);
            var ownerId = Guid.NewGuid();
            var ownerToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var nodeToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await using var transaction = await c.BeginTransactionAsync();
            var inserted = await Query(c, """
                INSERT INTO station_server(id,name,game_kind) VALUES(@p0,@p1,@p2)
                ON CONFLICT(id) DO NOTHING RETURNING id
                """, serverId, name, game);
            if (inserted.Count == 0) throw new Problem(409, "服务器 ID 已存在，原有账号和节点凭据未变更");
            await Query(c, "INSERT INTO station_account(id,name,token_hash) VALUES(@p0,@p1,@p2)", ownerId, ownerName, Digest(ownerToken));
            await Query(c, "INSERT INTO station_access VALUES(@p0,@p1,'owner')", ownerId, serverId);
            await Query(c, "INSERT INTO station_node_credential(server_id,token_hash) VALUES(@p0,@p1)", serverId, Digest(nodeToken));
            await Audit(c, serverId, h.Items["account"]!.ToString()!, "platform-admin", "platform.server.register",
                ownerId.ToString(), reason, null, new { name, game, ownerId }, h.Connection.RemoteIpAddress?.ToString());
            await transaction.CommitAsync();
            return Results.Json(new { serverId, ownerId, ownerToken, nodeToken }, statusCode: 201);
        });
    }

    static Task<List<Dictionary<string,object?>>> ServerHealth(NpgsqlConnection c,int offlineSeconds,Guid? workspace)=>Query(c,"""
                SELECT s.id,s.name,s.game_kind,s.node_id,n.name AS host_name,s.last_poll,s.acknowledged_at,s.process_owner,
                    s.process_status,s.process_reported_at,s.desired_process,l.plugin_version,ws.workspace_id,l.game_state->>'round' AS round_state,
                    coalesce(s.process_owner='managed' AND s.desired_process='stopped' AND s.process_status='stopped'
                        AND s.process_reported_at>=now()-make_interval(secs=>@p0),false) AS confirmed_stopped,
                    CASE WHEN s.game_kind='classified' THEN l.seen ELSE s.acknowledged_at END AS plugin_seen,l.events_dropped,
                    coalesce(s.last_poll >= now() - make_interval(secs=>@p0),false) AS node_online,
                    coalesce(CASE WHEN s.game_kind='classified' THEN l.seen >= now() - interval '20 seconds'
                        ELSE s.acknowledged_at >= now() - make_interval(secs=>@p0) END,false) AS game_online
                FROM station_server s LEFT JOIN station_live l ON l.server_id=s.id LEFT JOIN station_node_host n ON n.id=s.node_id
                LEFT JOIN station_workspace_server ws ON ws.server_id=s.id
                WHERE s.retired_at IS NULL AND (@p1::uuid IS NULL OR ws.workspace_id=@p1)
                ORDER BY s.name,s.id
                """,offlineSeconds,workspace);

    const string WorkspacesSql="""
        SELECT w.id,w.name,w.owner_id,a.name AS owner_name,l.email AS owner_email,
            CASE WHEN a.disabled_at IS NOT NULL THEN 'disabled' WHEN l.owner_enabled IS NOT TRUE THEN 'not_authorized' ELSE 'active' END AS owner_state
        FROM station_workspace w JOIN station_account a ON a.id=w.owner_id LEFT JOIN station_workspace_login l ON l.id=w.owner_id
        """;

    static async Task<IResult> ReadWorkspaces(HttpContext h,CancellationToken _)
    {
        var c=await RequireAdmin(h);
        var query=h.Request.Query;
        var keyword=query["q"].ToString().Trim();
        var status=query["status"].ToString();
        var rawPage=query["page"].ToString();
        const int size=30;
        int page=0;
        if(keyword.Length>254||status is not ("" or "active" or "disabled" or "not_authorized")||
           rawPage.Length>0&&(!int.TryParse(rawPage,NumberStyles.None,CultureInfo.InvariantCulture,out page)||page>int.MaxValue/size))
            throw new Problem(400,"空间筛选条件无效");
        var site=await SiteSettings.Policy(c);
        var rows=await Query(c,"WITH scopes AS ("+WorkspacesSql+") "+"""
            SELECT w.*,(SELECT count(*) FROM station_workspace_member m WHERE m.workspace_id=w.id) AS members,
                s.instances,s.connected
            FROM scopes w CROSS JOIN LATERAL (
                SELECT count(*) AS instances,count(*) FILTER(WHERE s.last_poll>=now()-make_interval(secs=>@p2)) AS connected
                FROM station_workspace_server ws JOIN station_server s ON s.id=ws.server_id WHERE ws.workspace_id=w.id
            ) s WHERE (@p0='' OR strpos(lower(concat_ws(' ',w.name,w.id::text,w.owner_name,w.owner_email)),lower(@p0))>0)
               AND (@p1='' OR w.owner_state=@p1)
            ORDER BY lower(w.name),w.id OFFSET @p3 LIMIT @p4
            """,keyword,status,site.NodeOfflineSeconds,page*size,size+1);
        return Results.Ok(new{workspaces=rows.Take(size),page,hasMore=rows.Count>size});
    }

    static async Task<IResult> ReadWorkspace(HttpContext h,Guid workspace)
    {
        var c=await RequireAdmin(h);
        var owner=(await Query(c,WorkspacesSql+" WHERE w.id=@p0",workspace)).SingleOrDefault()??throw new Problem(404,"未找到服主空间");
        var site=await SiteSettings.Policy(c);
        var servers=await ServerHealth(c,site.NodeOfflineSeconds,workspace);
        var counts=(await Query(c,"""
            SELECT (SELECT count(*) FROM station_workspace_member WHERE workspace_id=@p0) AS members,
                (SELECT count(*) FROM station_workspace_group WHERE workspace_id=@p0) AS roles,
                (SELECT count(*) FROM station_node_host WHERE workspace_id=@p0) AS hosts
            """,workspace)).Single();
        return Results.Ok(new{owner,servers,counts});
    }

    static async Task<NpgsqlConnection> RequireAdmin(HttpContext h)
    {
        var c = (NpgsqlConnection)h.Items["connection"]!;
        if ((await Query(c,"SELECT account_id FROM station_platform_admin WHERE account_id=@p0", h.Items["account"])).Count == 0)
            throw new Problem(403, "此操作需要中心平台管理员权限");
        return c;
    }
}
