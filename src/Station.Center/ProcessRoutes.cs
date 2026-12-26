// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using System.Text.Json;
using static Store;

static class ProcessRoutes
{
    public static void Map(WebApplication app, NpgsqlDataSource db)
    {
        app.MapPost("/node/{id:guid}/boot",async(HttpContext context,Guid id,JsonElement body)=>{
            var credential=NodeToken(context);
            if(credential==null)return Results.Unauthorized();
            if(body.ValueKind!=JsonValueKind.Object||!body.TryGetProperty("at",out var field)||field.ValueKind!=JsonValueKind.Number||
                !field.TryGetInt64(out var at)||at<=0||at>DateTime.UtcNow.Ticks/TimeSpan.TicksPerSecond+120)return Results.BadRequest();
            await using var c=await db.OpenConnectionAsync();
            await using var tx=await c.BeginTransactionAsync();
            var row=(await Query(c,"""
                SELECT s.host_boot,s.boot_resume,s.desired_process,s.process_owner,s.center_locked,s.maintenance,s.restart_paused
                FROM station_server s JOIN station_node_credential n ON s.id=n.server_id
                WHERE s.id=@p0 AND n.token_hash=@p1 AND s.retired_at IS NULL FOR UPDATE OF s
                """,id,Digest(credential))).SingleOrDefault();
            if(row==null)return Results.Unauthorized();
            if(row["process_owner"] is "platform")return Results.StatusCode(409);
            if(row["host_boot"] is long last && at<last)return Results.StatusCode(409);
            if(!Equals(row["host_boot"],at)){
                bool resume=row["boot_resume"] is true && row["center_locked"] is false && row["maintenance"] is false &&
                    row["restart_paused"] is false && row["desired_process"] is "running";
                await Query(c,"""
                    UPDATE station_server SET host_boot=@p1,desired_process=@p2,process_reset=false,
                        game_session=NULL,game_pid=NULL,terminate_session=NULL,restart_pending=false,
                        process_status=NULL,process_reported_at=NULL,process_revision=process_revision+1 WHERE id=@p0
                    """,id,at,resume?"running":"stopped");
                await Audit(c,id,"node:"+id,"node","process.boot",null,"",row,new{at,resume},null);
            }
            await tx.CommitAsync();
            return Results.NoContent();
        });
        app.MapGet("/node/{id:guid}/process", async (HttpContext context, Guid id) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            await using var connection = await db.OpenConnectionAsync();
            var credential = NodeToken(context);
            if (credential == null) return Results.Unauthorized();
            var state = (await Query(connection, """
                SELECT CASE WHEN s.center_locked OR s.maintenance OR task.plugin_stop AND
                    -- EndSession may report the exit before the supervisor ticks to 'stopped'.
                    -- Keep the stop across that poll so the independent installer can run.
                    (s.process_status='stopped' OR
                       (s.terminate_session IS NOT NULL AND s.game_session IS NULL AND s.game_pid IS NULL
                          AND s.process_status IN ('running','stopping','stop_requires_operator')) OR
                       s.game_session=s.terminate_session AND
                       (task.empty OR s.process_status IN ('stopping','stop_requires_operator')))
                    THEN 'stopped' ELSE s.desired_process END AS desired,
                    s.process_revision AS revision,s.process_reset AS reset,s.process_owner,s.restart_paused AS paused,
                    CASE WHEN s.desired_process='stopped' AND s.terminate_before>now() THEN s.terminate_session
                    -- An automatic stop is pinned to the original process. Only after the
                    -- supervisor's 20s graceful stop timeout can an empty game be ended.
                    WHEN s.terminate_before IS NULL AND s.terminate_session=s.game_session AND s.game_pid>0
                      AND s.process_owner='managed' AND s.process_status='stop_requires_operator'
                      AND s.process_control_v2 AND s.process_ack_revision=s.process_revision
                      AND s.process_reported_at>=now()-interval '10 seconds'
                      AND s.retired_at IS NULL AND NOT s.center_locked AND NOT s.maintenance AND NOT s.restart_paused
                      AND task.empty AND (task.plugin_stop OR (s.desired_process='stopped' AND
                          (s.restart_pending OR EXISTS (
                              SELECT FROM station_node_upgrade u WHERE u.server_id=s.id AND u.status='queued'
                              AND u.requested>now()-interval '3 minutes' AND u.resume_revision=s.process_revision
                              AND u.credential_revision=s.credential_revision AND l.game_state->>'round'='waiting'
                          ))))
                    THEN s.terminate_session END AS terminate
                FROM station_server s JOIN station_node_credential n ON n.server_id=s.id
                LEFT JOIN station_live l ON l.server_id=s.id
                CROSS JOIN LATERAL (SELECT
                    l.seen>=now()-interval '10 seconds' AND l.roster='[]'::jsonb
                        AND l.game_state->>'round' IN ('waiting','started') AS empty,
                    EXISTS(SELECT FROM station_plugin_requirement q JOIN station_rollout r ON r.release_id=q.release_id
                        WHERE q.server_id=s.id AND r.server_id=s.id AND q.verified IS NULL AND r.status='waiting_stop'
                        AND s.desired_process='running' AND NOT s.restart_paused AND s.retired_at IS NULL)
                        AS plugin_stop) task
                WHERE s.id=@p0 AND n.token_hash=@p1
                """, id, Digest(credential))).SingleOrDefault();
            return state == null ? Results.Unauthorized() : Equals(state["process_owner"],"platform") ? Results.StatusCode(409) : Results.Ok(state);
        });
        app.MapPost("/node/{id:guid}/process", async (HttpContext context, Guid id, JsonElement body) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            var credential = NodeToken(context);
            if (credential == null) return Results.Unauthorized();
            if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("status", out var field) || field.ValueKind != JsonValueKind.String)
                return Results.BadRequest();
            var status = field.GetString();
            if (status is not ("starting" or "running" or "stopped" or "stopping" or "cooldown" or "restart_limit" or "untracked_process" or "stop_requires_operator" or "supervisor_error"))
                return Results.BadRequest();
            await using var transaction = await connection.BeginTransactionAsync();
            var previous = (await Query(connection, """
                SELECT s.process_status,s.process_owner,s.process_revision,s.restart_pending,s.center_locked,s.maintenance
                FROM station_server s JOIN station_node_credential n ON n.server_id=s.id
                WHERE s.id=@p0 AND n.token_hash=@p1 FOR UPDATE OF s
                """, id, Digest(credential))).SingleOrDefault();
            if (previous == null) return Results.Unauthorized();
            if(Equals(previous["process_owner"],"platform"))return Results.StatusCode(409);
            long? revision=body.TryGetProperty("revision",out var rev)&&rev.ValueKind==JsonValueKind.Number&&rev.TryGetInt64(out var v)?v:null;
            if(revision!=null&&!Equals(revision,previous["process_revision"]))return Results.StatusCode(409);
            string? session=body.TryGetProperty("session",out var sid)&&sid.ValueKind==JsonValueKind.String&&Guid.TryParseExact(sid.GetString(),"N",out var key)?key.ToString("N"):null;
            int? pid=session!=null&&body.TryGetProperty("pid",out var process)&&process.ValueKind==JsonValueKind.Number&&process.TryGetInt32(out var number)&&number>0?number:null;
            bool? Flag(string name)=>body.TryGetProperty(name,out var x)&&x.ValueKind is JsonValueKind.True or JsonValueKind.False?x.GetBoolean():null;
            if(status=="stopped" && (pid!=null || session!=null))return Results.BadRequest();
            var restart=revision!=null&&status=="stopped"&&previous["restart_pending"] is true&&
                previous["center_locked"] is false&&previous["maintenance"] is false;
            await Query(connection, """
                UPDATE station_server SET process_status=@p0,process_reported_at=now(),process_ack_revision=@p2::bigint,
                    process_control_v2=@p2::bigint IS NOT NULL,game_session=@p4,game_pid=@p5,
                    node_elevated=@p6,node_service=@p7,terminate_session=CASE WHEN @p0='stopped' THEN NULL ELSE terminate_session END,
                    desired_process=CASE WHEN @p3 THEN 'running' ELSE desired_process END,
                    process_revision=process_revision+CASE WHEN @p3 THEN 1 ELSE 0 END,
                    restart_pending=CASE WHEN @p3 THEN false ELSE restart_pending END WHERE id=@p1
                """,status,id,revision,restart,session,pid,Flag("elevated"),Flag("service"));
            if(restart)await Audit(connection,id,"node:"+id,"node","process.restart.resume",null,"",null,new{revision},null);
            if (!Equals(previous["process_status"], status))
                await Audit(connection, id, "node:" + id, "node", "process.observed", null,
                    "节点进程状态变更", previous["process_status"], status, context.Connection.RemoteIpAddress?.ToString());
            await transaction.CommitAsync();
            return Results.NoContent();
        });
    }

    public static async Task<object> Set(NpgsqlConnection connection, Guid server, Guid actor, string role, JsonElement body, string? ip)
    {
        if (role != "owner") throw new Problem(403, "仅服主可操作进程");
        string desired = Input.Text(body, "desired", 16);
        if (desired is not ("running" or "stopped")) throw new Problem(400, "无效的进程目标状态");
        string reason = Input.AuditNote(body);
        bool reset = body.TryGetProperty("reset", out var flag) && flag.ValueKind == JsonValueKind.True;
        var old = (await Query(connection, "SELECT desired_process,process_revision,process_reset,process_owner,center_locked,maintenance,retired_at FROM station_server WHERE id=@p0 FOR UPDATE", server)).Single();
        if(old["retired_at"]!=null||old["center_locked"] is true||old["maintenance"] is true)
            throw new Problem(409,"当前逻辑服已移除、中心锁定或处于维护状态");
        if(Equals(old["process_owner"],"platform"))throw new Problem(409,"游戏进程由云平台托管，请使用平台面板");
        var current = (await Query(connection, """
            UPDATE station_server SET desired_process=@p0,process_revision=process_revision+1,process_reset=@p1,restart_pending=false,restart_paused=false
            WHERE id=@p2 RETURNING desired_process,process_revision,process_reset
            """, desired, reset, server)).Single();
        await Audit(connection, server, actor.ToString(), role, "process.desired", null, reason, old, current, ip);
        return current;
    }

    public static async Task RecordOwnership(NpgsqlConnection connection,Guid server,string mode)
    {
        if(mode is not ("managed" or "platform"))return;
        var old=(await Query(connection,"SELECT process_owner,desired_process FROM station_server WHERE id=@p0 FOR UPDATE",server)).Single();
        if(!Equals(old["process_owner"],mode)){
            await Query(connection,"""
                UPDATE station_server SET process_owner=@p1,game_session=NULL,game_pid=NULL,terminate_session=NULL,
                  host_boot=CASE WHEN @p1='platform' THEN NULL ELSE host_boot END,boot_resume=CASE WHEN @p1='platform' THEN false ELSE boot_resume END,
                  desired_process=CASE WHEN @p1='platform' THEN NULL ELSE desired_process END,
                  process_revision=CASE WHEN @p1='platform' THEN process_revision+1 ELSE process_revision END,
                  process_reset=CASE WHEN @p1='platform' THEN false ELSE process_reset END,
                  process_status=NULL,process_reported_at=NULL
                WHERE id=@p0
                """,server,mode);
            if(mode=="platform")await Query(connection,"UPDATE station_rollout SET status='cancelled' WHERE server_id=@p0 AND status IN ('queued','waiting_stop','error')",server);
            await Audit(connection,server,"node:"+server,"node","process.ownership",null,"节点声明进程托管模式",old,new{mode},null);
        }
    }
    internal static string? NodeToken(HttpContext context)
    {
        var auth = context.Request.Headers.Authorization.ToString();
        return auth.Length == 71 && auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth[7..] : null;
    }
}


