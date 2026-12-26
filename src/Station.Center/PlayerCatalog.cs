// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using static Store;

static class PlayerCatalog
{
    const int PageSize=25;
    sealed record Access(NpgsqlConnection Db, Guid[] Servers, bool Owner, bool Audit, bool Rules);

    static async Task<Access> Scope(HttpContext h)
    {
        var c=(NpgsqlConnection)h.Items["connection"]!;
        var a=(WorkspacePrincipal)h.Items["workspace"]!;
        var rows=await Query(c,"""
            SELECT s.id,g.permissions
            FROM station_workspace w JOIN station_workspace_history ws ON ws.workspace_id=w.id
            JOIN station_server s ON s.id=ws.server_id
            LEFT JOIN station_workspace_member m ON m.workspace_id=w.id AND m.email=@p3
            LEFT JOIN station_workspace_group g ON g.id=m.group_id AND g.workspace_id=w.id
            LEFT JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=w.id AND gs.server_id=s.id
            WHERE station_operable(s.id) AND s.game_kind='classified' AND ((@p0='owner' AND w.owner_id=@p1)
              OR (@p0='member' AND w.id=@p2 AND gs.server_id IS NOT NULL))
            """,a.Role,a.Id,a.Scope,a.Email);
        bool owner=a.Role=="owner";
        var grants=owner?WorkspacePermissions.Keys:
            WorkspacePermissions.Expand(rows.FirstOrDefault()?["permissions"] as string[]??[]);
        if(!grants.Contains("penalty.read")||!grants.Contains("live.read"))
            throw new Problem(403,"玩家目录需要在线查看和处罚查看权限");
        var ids=rows.Select(r=>(Guid)r["id"]!).ToArray();
        var filter=h.Request.Query["server"].ToString();
        if(filter!=""){
            if(!Guid.TryParse(filter,out var selected)||!ids.Contains(selected))
                throw new Problem(403,"没有此逻辑服的档案权限");
            ids=[selected];
        }
        return new(c,ids,owner,grants.Contains("audit.read"),grants.Contains("rule.read")||grants.Contains("rule.edit"));
    }

    // A player must have local evidence. A site-wide ban alone never reveals a foreign player list.
    const string Sources="""
        WITH live AS (
            SELECT l.server_id,p->>'Identity' AS player,l.seen FROM station_live l,
                LATERAL jsonb_array_elements(l.roster) p
            WHERE l.server_id=ANY(@p0) AND l.seen>statement_timestamp()-interval '20 seconds'
        ), observed AS (
            SELECT server_id,player,first_seen,last_seen FROM station_player_activity WHERE server_id=ANY(@p0)
            UNION ALL SELECT server_id,player,first_seen,last_seen FROM station_player_alias WHERE server_id=ANY(@p0)
            UNION ALL SELECT server_id,player,seen,seen FROM live
            UNION ALL SELECT server_id,player,NULL,NULL FROM station_visible_penalty WHERE server_id=ANY(@p0)
            UNION ALL SELECT d.server_id,p.player,NULL,NULL FROM station_warning_delivery d
                JOIN station_visible_penalty p ON p.id=d.warning_id WHERE d.server_id=ANY(@p0)
            UNION ALL SELECT b.server_id,p.player,NULL,NULL FROM station_ban_group_server b
                JOIN station_visible_penalty p ON p.ban_group_id=b.group_id WHERE b.server_id=ANY(@p0)
            UNION ALL SELECT server_id,uid::text||'@classified',NULL,NULL FROM station_game_identity WHERE server_id=ANY(@p0)
        )
        """;

    const string Counts="""
        SELECT count(*) FILTER(WHERE p.kind='warning') AS warnings,count(*) FILTER(WHERE p.kind='ban') AS bans
        FROM station_visible_penalty p JOIN station_server src ON src.id=p.server_id AND src.game_kind='classified'
        WHERE p.player=h.player AND p.revoked IS NULL AND (p.expires IS NULL OR p.expires>now())
          AND ((p.kind='warning' AND EXISTS(SELECT 1 FROM station_warning_delivery d
                WHERE d.warning_id=p.id AND d.server_id=ANY(@p0) AND d.counted))
            OR (p.kind='ban' AND (p.proposal_id IS NOT NULL OR (p.ban_group_id IS NULL AND p.server_id=ANY(@p0))
                OR EXISTS(SELECT 1 FROM station_ban_group_server b WHERE b.group_id=p.ban_group_id AND b.server_id=ANY(@p0)))))
        """;

    public static async Task<IResult> List(HttpContext h,CancellationToken _)
    {
        var scope=await Scope(h);
        var q=h.Request.Query;
        string term=q["q"].ToString().Trim(), status=q["status"].ToString(), penalty=q["penalty"].ToString();
        if(term.Length>80||term.Any(char.IsControl)||status is not ("" or "online" or "offline" or "unknown")
            ||penalty is not ("" or "warning" or "ban" or "clean"))throw new Problem(400,"玩家筛选条件无效");
        var offset=Offset(h);
        var rows=await Query(scope.Db,$"""
            {Sources}, history AS (
                SELECT player,max(last_seen) AS last_seen,
                    (array_agg(server_id ORDER BY last_seen DESC NULLS LAST,server_id))[1] AS server_id
                FROM observed WHERE player ~ '^[1-9][0-9]*@classified$' GROUP BY player
            ), matches AS (
                SELECT split_part(h.player,'@',1) AS uid,h.server_id,s.name AS server_name,h.last_seen,n.nickname,
                    counts.warnings,counts.bans,CASE WHEN EXISTS (SELECT 1 FROM live l WHERE l.player=h.player) THEN 'online'
                    WHEN NOT EXISTS(SELECT 1 FROM station_server x LEFT JOIN station_live l ON l.server_id=x.id
                        WHERE x.id=ANY(@p0) AND x.retired_at IS NULL AND (l.seen>statement_timestamp()-interval '20 seconds') IS NOT TRUE) THEN 'offline'
                    ELSE 'unknown' END AS status
                FROM history h JOIN station_server s ON s.id=h.server_id
                CROSS JOIN LATERAL ({Counts}) counts
                LEFT JOIN LATERAL (SELECT nickname FROM station_player_name n
                    WHERE n.server_id=ANY(@p0) AND n.player=h.player ORDER BY n.seen DESC,n.server_id LIMIT 1) n ON true
                WHERE @p1='' OR starts_with(split_part(h.player,'@',1),@p1)
                    OR EXISTS(SELECT 1 FROM station_player_alias a WHERE a.server_id=ANY(@p0) AND a.player=h.player
                        AND strpos(lower(a.nickname),lower(@p1))>0)
            )
            SELECT * FROM matches WHERE (@p2='' OR status=@p2)
                AND (@p3='' OR (@p3='ban' AND bans>0) OR (@p3='warning' AND warnings>0)
                    OR (@p3='clean' AND warnings=0 AND bans=0))
            ORDER BY (uid=@p1) DESC,last_seen DESC NULLS LAST,uid LIMIT @p4 OFFSET @p5
            """,scope.Servers,term,status,penalty,PageSize+1,offset);
        return Page(rows);
    }

    static int Offset(HttpContext h)
    {
        if(!h.Request.Query.ContainsKey("offset"))return 0;
        if(!int.TryParse(h.Request.Query["offset"],out int offset)||offset<0||offset>10000000)
            throw new Problem(400,"分页位置不正确");
        return offset;
    }

    static IResult Page(List<Dictionary<string,object?>> rows)=>
        Results.Ok(new{rows=rows.Take(PageSize),more=rows.Count>PageSize});

    public static async Task<IResult> Profile(HttpContext h,string uid,CancellationToken _)
    {
        var scope=await Scope(h);
        if(!long.TryParse(uid,out long numeric)||numeric<=0||numeric.ToString()!=uid)
            throw new Problem(400,"请输入有效的数字 UID");
        var player=uid+"@classified";
        var db=scope.Db;
        var servers=scope.Servers;
        var q=h.Request.Query;
        var section=q["section"].ToString();
        if(section is "events" or "actions" && !scope.Audit)throw new Problem(403,"没有游戏日志或管理记录查看权限");
        if(section=="titles"&&!scope.Owner)throw new Problem(403,"仅服主可查看完整身份组权限");
        if(section=="effects"&&!scope.Rules)throw new Problem(403,"没有警告规则查看权限");
        var offset=Offset(h);
        var summary=(await Query(db,$"""
            {Sources}
            SELECT h.first_seen,h.last_seen,c.warnings,c.bans,
                (SELECT nickname FROM station_player_name WHERE server_id=ANY(@p0) AND player=@p1
                    ORDER BY seen DESC,server_id LIMIT 1) AS nickname
            FROM (SELECT player,min(first_seen) AS first_seen,max(last_seen) AS last_seen
                FROM observed WHERE player=@p1 GROUP BY player) h
            CROSS JOIN LATERAL ({Counts}) c
            """,servers,player)).SingleOrDefault();
        if(summary==null)throw new Problem(404,"未找到可见记录");
        if(section==""){
            var aliases=await Query(db,"""
                SELECT nickname,min(first_seen) AS first_seen,max(last_seen) AS last_seen
                FROM station_player_alias WHERE server_id=ANY(@p0) AND player=@p1
                GROUP BY nickname ORDER BY max(last_seen) DESC,nickname
                """,servers,player);
            var local=await Query(db,"""
                SELECT s.id,s.name,count(*) AS warnings FROM station_warning_delivery d
                JOIN station_server s ON s.id=d.server_id JOIN station_visible_penalty p ON p.id=d.warning_id
                WHERE d.server_id=ANY(@p0) AND p.player=@p1 AND d.counted AND p.revoked IS NULL
                    AND (p.expires IS NULL OR p.expires>now()) GROUP BY s.id,s.name ORDER BY s.name
                """,servers,player);
            return Results.Ok(new {summary,aliases,local});
        }
        if(section=="sessions")return Page(await Query(db,Sessions,servers,player,PageSize+1,offset,Bound("from"),Bound("until")));
        if(section=="events")return Page(await Query(db,Events,servers,player,PageSize+1,offset,LogQueries.SelectedKinds(q)));
        string sql=section switch {
            "actions"=>Actions, "titles"=>Titles, "effects"=>Effects,
            _=>throw new Problem(400,"未知档案分区")
        };
        return Page(await Query(db,sql,servers,player,PageSize+1,offset));

        DateTime? Bound(string field){
            if(!q.ContainsKey(field))return null;
            if(!DateTimeOffset.TryParse(q[field],out var when))throw new Problem(400,"时间筛选无效");
            return when.UtcDateTime;
        }
    }

    // Pair only adjacent boundaries in the same boot. A missing leave stays unknown.
    const string Sessions="""
        WITH boundaries AS (
            SELECT e.*,lag(kind) OVER w AS previous,lead(kind) OVER w AS next,
                lead(at) OVER w AS next_at,lead(ordinal) OVER w AS next_seq
            FROM station_game_event e WHERE server_id=ANY(@p0) AND player=@p1 AND kind IN ('join','leave')
            WINDOW w AS (PARTITION BY server_id,boot ORDER BY ordinal)
        ), visits AS (
            SELECT *,CASE WHEN kind='join' THEN at END AS entered,
                CASE WHEN kind='leave' THEN at WHEN next='leave' AND next_at>=at THEN next_at END AS exited
            FROM boundaries WHERE kind='join' OR previous IS DISTINCT FROM 'join'
        )
        SELECT s.name AS server,n.name AS node,v.entered,v.exited,
            CASE WHEN v.entered IS NOT NULL THEN (SELECT state FROM station_game_event e
                WHERE e.server_id=v.server_id AND e.boot=v.boot AND e.player=@p1 AND e.kind='team'
                    AND e.ordinal>v.ordinal AND (v.next_seq IS NULL OR e.ordinal<v.next_seq)
                ORDER BY e.ordinal LIMIT 1) END AS team,
            v.entered IS NOT NULL AND v.next_seq IS NULL AND EXISTS(
                SELECT 1 FROM station_live l, LATERAL jsonb_array_elements(l.roster) p
                WHERE l.server_id=v.server_id AND l.boot=v.boot AND l.seen>now()-interval '20 seconds'
                AND p->>'Identity'=@p1 AND v.entered>to_timestamp(coalesce((l.session_floor->>(p->>'Session'))::bigint,0))
            ) AS current
        FROM visits v JOIN station_server s ON s.id=v.server_id LEFT JOIN station_node_host n ON n.id=s.node_id
        WHERE (@p4::timestamptz IS NULL OR coalesce(v.exited,v.next_at,now())>=@p4)
            AND (@p5::timestamptz IS NULL OR coalesce(v.entered,v.exited)<@p5)
        ORDER BY v.at DESC,v.id DESC LIMIT @p2 OFFSET @p3
        """;

    const string Events="""
        SELECT e.id::text,e.at,s.name AS server,e.kind,e.state,
            split_part(e.player,'@',1) AS uid,a.nickname,
            split_part(e.other_player,'@',1) AS other,b.nickname AS other_name
        FROM station_game_event e JOIN station_server s ON s.id=e.server_id
        LEFT JOIN station_player_name a ON a.server_id=e.server_id AND a.player=e.player
        LEFT JOIN station_player_name b ON b.server_id=e.server_id AND b.player=e.other_player
        WHERE e.server_id=ANY(@p0) AND (e.player=@p1 OR e.other_player=@p1)
          AND (cardinality(@p4::text[])=0 OR e.kind=ANY(@p4))
        ORDER BY e.at DESC,e.id DESC LIMIT @p2 OFFSET @p3
        """;

    const string Actions="""
        SELECT e.seq::text AS id,e.at,s.name AS server,e.server_id,e.operation,a.name AS actor,e.role,
            CASE WHEN e.operation LIKE 'game.%.result' THEN e.after_data->>'Status' END AS outcome
        FROM station_audit e JOIN station_server s ON s.id=e.server_id
        LEFT JOIN station_account a ON a.id::text=e.actor
        WHERE e.server_id=ANY(@p0) AND e.target IN (@p1,split_part(@p1,'@',1))
        ORDER BY e.seq DESC LIMIT @p2 OFFSET @p3
        """;

    const string Effects="""
        SELECT d.created_at AS at,s.name AS server,d.action,d.seconds,d.rule_version,d.count_at_trigger,
            p.original,p.at AS warned,
            CASE WHEN d.state='queued' AND cmd.deadline<=now()
                THEN CASE WHEN cmd.sent IS NULL THEN 'expired' ELSE 'unknown' END
                ELSE d.state END AS outcome
        FROM station_disposition d JOIN station_visible_penalty p ON p.id=d.warning_id
        JOIN station_server s ON s.id=d.server_id LEFT JOIN station_live_command cmd ON cmd.disposition_id=d.id
        WHERE d.server_id=ANY(@p0) AND p.player=@p1
        ORDER BY d.created_at DESC,d.id DESC LIMIT @p2 OFFSET @p3
        """;

    const string Titles="""
        SELECT s.name AS server,m.title_number,p.group_name,g.number AS group_number,
            p.rights,p.panel_access AS panel,p.reserved_slot AS reserved,s.acknowledged_at,
            coalesce(m.custom_title<>'[]',false) AS custom,p.title,p.leader
        FROM station_game_identity p JOIN station_server s ON s.id=p.server_id
        LEFT JOIN station_identity_member m ON m.server_id=p.server_id AND m.uid=p.uid
        LEFT JOIN station_identity_group g ON g.id=m.group_id AND g.server_id=m.server_id
        WHERE p.server_id=ANY(@p0) AND p.uid=split_part(@p1,'@',1)::bigint
        ORDER BY s.name,p.server_id LIMIT @p2 OFFSET @p3
        """;
}
