// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using static Store;

static partial class WorkspaceAdmin
{
    static async Task<IResult> LiveRoster(HttpContext h, CancellationToken _)
    {
        var c=Connection(h);
        var a=Account(h);
        var space=await FindSpace(c,a);
        var owner=a.Role=="owner" && Equals(space?["owner_id"],a.Id);
        var permissions=Array.Empty<string>();
        if (owner) permissions=Permissions;
        else if (space!=null && a.Role=="member")
        {
            var group=(await Query(c,"""
                SELECT g.permissions FROM station_workspace_member m
                JOIN station_workspace_group g ON g.id=m.group_id AND g.workspace_id=m.workspace_id
                WHERE m.workspace_id=@p0 AND m.email=@p1
                """,a.Scope,a.Email)).SingleOrDefault();
            if (group?["permissions"] is string[] scopes) permissions=WorkspacePermissions.Expand(scopes);
        }
        if (!owner && !permissions.Contains("live.read"))
            throw new Problem(403,"当前身份没有查看实时玩家的权限，请使用服主账号或联系服主授权。");

        // Never look up history by UID alone. Node event batches can arrive after the roster.
        // A join in the same second as the preceding snapshot is ambiguous on reconnection.
        var rows=await Query(c,"""
            WITH visible AS (
                SELECT s.id,s.name,l.boot,l.seen,l.tick,l.plugin_version,l.roster,l.session_floor,l.game_state->>'round' AS round,
                    greatest(0,least(20000,20000-extract(epoch FROM statement_timestamp()-l.seen)*1000))::int AS ttl,
                    coalesce(s.last_poll>statement_timestamp()-make_interval(secs=>@p3),false) AS connected
                FROM station_workspace_server ws JOIN station_server s ON s.id=ws.server_id
                LEFT JOIN station_live l ON l.server_id=s.id
                WHERE station_operable(s.id) AND ws.workspace_id=@p0 AND s.game_kind='classified' AND (@p1 OR EXISTS(
                    SELECT 1 FROM station_workspace_member m
                    JOIN station_workspace_group g ON g.id=m.group_id AND g.workspace_id=m.workspace_id
                    JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=g.workspace_id
                    WHERE m.workspace_id=ws.workspace_id AND m.email=@p2 AND gs.server_id=s.id
                      AND g.permissions && ARRAY['live.read','live']::text[]))
            )
            SELECT s.id,s.name,s.connected,s.boot,s.tick::text,s.seen,s.ttl,s.round,s.plugin_version,
                split_part(p->>'Identity','@',1) AS uid,p->>'Name' AS nickname,p->>'Session' AS session,
                p->>'Location' AS location,(p->>'LatencyMs')::int AS latency_ms,(p->>'Protected')::boolean AS protected,
                detail.team,detail.role
            FROM visible s
            LEFT JOIN LATERAL jsonb_array_elements(CASE WHEN s.ttl>0 THEN s.roster ELSE '[]'::jsonb END) p ON true
            LEFT JOIN LATERAL (
                SELECT kind,ordinal,at FROM station_game_event
                WHERE server_id=s.id AND boot=s.boot AND player=p->>'Identity' AND kind IN ('join','leave')
                ORDER BY ordinal DESC LIMIT 1
            ) edge ON true
            LEFT JOIN LATERAL (
                SELECT (SELECT state FROM station_game_event
                        WHERE server_id=s.id AND boot=s.boot AND player=p->>'Identity'
                          AND kind='team' AND ordinal>edge.ordinal ORDER BY ordinal DESC LIMIT 1) AS team,
                       (SELECT state FROM station_game_event
                        WHERE server_id=s.id AND boot=s.boot AND player=p->>'Identity'
                          AND kind='role' AND ordinal>edge.ordinal ORDER BY ordinal DESC LIMIT 1) AS role
                WHERE edge.kind='join'
                  AND edge.at>to_timestamp(coalesce((s.session_floor->>(p->>'Session'))::bigint,0))
            ) detail ON true
            ORDER BY s.name,s.id,nickname,uid,session
            """,space!["id"],owner,a.Email,(await SiteSettings.Policy(c)).NodeOfflineSeconds);
        var servers=rows.GroupBy(row=>row["id"]).Select(group=>{
            var s=group.First();
            var players=group.Where(r=>r["uid"]!=null).ToArray();
            var duplicates=players.GroupBy(r=>r["uid"]).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
            return new {
                id=s["id"],name=s["name"],connected=s["connected"],boot=s["boot"],tick=s["tick"],
                seen=s["seen"],ttl=s["ttl"],round=s["round"],
                latencySupported=Version.TryParse(s["plugin_version"] as string,out var version)&&version>=new Version(0,9,13),
                players=players.Select(r=>{
                    var ambiguous=duplicates.Contains(r["uid"]);
                    return new {
                        uid=r["uid"],nickname=r["nickname"],session=r["session"],location=r["location"],latencyMs=r["latency_ms"],
                        isProtected=r["protected"],ambiguous,team=ambiguous?null:r["team"],role=ambiguous?null:r["role"]
                    };
                })
            };
        });
        return Results.Ok(new {actor=a.Id,a.Name,a.Role,workspace=space["name"],scope=space["id"],permissions,servers});
    }
}
