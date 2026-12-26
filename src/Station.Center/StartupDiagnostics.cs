// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using System.Text.Json;
using static Store;

static partial class InstanceDesk
{
    // Read a fixed, non-editable log only for a stalled launch. Never persist raw logs.
    public static string LaunchReason(string log){
        if(log.Contains("Game round manager available")||log.Contains("Server listening on port"))return "游戏日志已就绪，请核对当前进程与插件心跳";
        if(log.Contains("504: Gateway time-out")||log.Contains("504 Gateway"))return "游戏主服务器返回 504，等待上游恢复";
        if(log.Contains("Could not resolve host")||log.Contains("Curl error 6:"))return "游戏域名解析失败，请检查节点 DNS";
        if(log.Contains("Address already in use")||log.Contains("10048"))return "游戏监听端口已被占用";
        if(log.Contains("Curl error 28:")||log.Contains("request timed out",StringComparison.OrdinalIgnoreCase))return "游戏网络请求超时";
        if(log.Contains("Curl error 7:")||log.Contains("Failed to connect to"))return "节点无法连接游戏主服务器";
        if(log.Contains("Resolving master server host"))return "游戏尚未完成主服务器连接，请检查启动日志";
        return "等待游戏初始化，请查看 Logs/Station-Startup.log";
    }

    public sealed class StartupChecks(NpgsqlDataSource db,ILogger<StartupChecks> logger):BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stop){
            using var timer=new PeriodicTimer(TimeSpan.FromSeconds(30));
            while(await timer.WaitForNextTickAsync(stop)){
                try{
                    List<Dictionary<string,object?>> rows;
                    await using(var c=await db.OpenConnectionAsync(stop))
                        rows=await Query(c,"""
                            SELECT s.id,l.boot,n.token_hash FROM station_server s
                            JOIN station_live l ON l.server_id=s.id
                            JOIN station_node_credential n ON n.server_id=s.id
                            WHERE s.game_kind='classified' AND s.process_owner='managed' AND s.retired_at IS NULL
                              AND s.desired_process='running' AND s.process_status='running' AND NOT s.center_locked AND NOT s.maintenance
                              AND l.seen>now()-interval '15 seconds' AND l.game_state->>'round'='unavailable'
                              AND l.roster='[]'::jsonb AND l.tick>=20
                              AND NOT EXISTS(SELECT FROM station_audit a WHERE a.server_id=s.id AND a.operation='process.startup.check'
                                  AND a.target=l.boot::text AND a.at>now()-interval '12 hours')
                            LIMIT 4
                            """);
                    foreach(var row in rows){
                        if(stop.IsCancellationRequested)return;
                        var id=(Guid)row["id"]!;
                        var boot=(Guid)row["boot"]!;
                        if(!Busy.TryAdd(id,0))continue;
                        string reason;
                        try{
                            var response=(JsonElement)await Pull(id,(string)row["token_hash"]!,new{action="read",path="Logs/Station-Startup.log",page=0});
                            reason=LaunchReason(response.GetProperty("text").GetString()??"");
                        }catch(Exception e) when (e is Problem or TimeoutException or JsonException or KeyNotFoundException or InvalidOperationException){
                            reason="未取得启动日志，请在节点查看 Logs/Station-Startup.log";
                        }finally{Busy.TryRemove(id,out _);}
                        await using var c=await db.OpenConnectionAsync(stop);
                        await Audit(c,id,"startup-monitor","node","process.startup.check",boot.ToString(),reason,null,null,null);
                    }
                }catch(Exception ex) when(!stop.IsCancellationRequested){logger.LogWarning("Startup check unavailable: {Kind}",ex.GetType().Name);}
            }
        }
    }
}
