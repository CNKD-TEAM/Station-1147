// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using Npgsql;
using static Store;

static class PlayerHistory
{
    const int PageSize=25;
    // Use the immutable penalty id, never infer the revoker from a nearby event for this player.
    internal const string Revoker="""
        CASE WHEN p.revoked IS NOT NULL THEN (
            SELECT admin.name FROM station_audit l JOIN station_account admin ON admin.id::text=l.actor
            WHERE l.server_id=p.server_id AND l.target=p.player
              AND l.operation IN ('warning.revoke','ban.revoke','ban.group.revoke','global.revoke')
              AND coalesce(l.after_data->>'penalty',l.before_data->>'id')=p.id::text
            ORDER BY l.seq DESC LIMIT 1
        ) END
        """;

    public static async Task<IResult> Browse(NpgsqlConnection c,Guid server,string source,bool warnings,
        IQueryCollection q,string role,string[]? permissions)
    {
        const int size=40;
        bool browse=q["browse"]=="1";
        string search=browse?q["q"].ToString().Trim():"";
        string status=browse?q["status"].ToString():"";
        if(search.Length>128||search.Any(char.IsControl))throw new Problem(400,"搜索内容不能超过 128 个字符或包含控制字符");
        if(status is not ("" or "active" or "expired" or "revoked" or "cleared" or "failed"))
            throw new Problem(400,"处罚状态无效");
        DateTime? before=null;
        Guid? beforeId=null;
        if(browse&&(q.ContainsKey("beforeAt")||q.ContainsKey("beforeId"))){
            if(!Guid.TryParse(q["beforeId"],out var id))throw new Problem(400,"分页位置无效");
            before=CursorTime(q["beforeAt"]);
            beforeId=id;
        }
        var rows=await Query(c,$"""
            SELECT r.*,n.nickname FROM ({source}) r
            LEFT JOIN station_player_name n ON n.player=r.player AND n.server_id=@p0
            WHERE (@p1='' OR strpos(lower(concat_ws(' ',r.player,n.nickname,r.original,r.english,r.actor_name,r.revoker_name)),lower(@p1))>0)
              AND (@p2='' OR CASE @p2
                    WHEN 'failed' THEN r.translation_status='failed'
                    WHEN 'revoked' THEN r.revoked IS NOT NULL
                    WHEN 'expired' THEN r.revoked IS NULL AND r.expires<=now()
                    ELSE r.revoked IS NULL AND (r.expires IS NULL OR r.expires>now()) AND
                        (r.counted IS FALSE)=(@p2='cleared') END)
              AND (@p3::timestamptz IS NULL OR (r.at,r.id)<(@p3::timestamptz,@p4::uuid))
            ORDER BY r.at DESC,r.id DESC LIMIT @p5
            """,server,search,status,before,beforeId,browse?size+1:200);
        foreach(var row in rows){
            var permission=(row.GetValueOrDefault("kind") as string??"warning")+".revoke";
            row["can_revoke"]=(!warnings||Equals(row["source"],server)) &&
                (role=="owner"||role=="manager"&&(permissions==null||permissions.Contains(permission)));
        }
        if(!browse)return Results.Ok(rows);
        var next=rows.Count>size?new{at=rows[size-1]["at"],id=rows[size-1]["id"]}:null;
        return Results.Ok(new{rows=rows.Take(size),next});
    }
    const string AllowedServers="""
        WITH allowed AS (
            SELECT ws.server_id FROM station_workspace_history ws JOIN station_server gate ON gate.id=ws.server_id AND station_operable(gate.id) JOIN station_workspace w ON w.id=ws.workspace_id
            WHERE (@p0='owner' AND w.owner_id=@p1) OR (@p0='member' AND w.id=@p2 AND EXISTS (
                SELECT 1 FROM station_workspace_member m
                JOIN station_workspace_group g ON g.id=m.group_id AND g.workspace_id=m.workspace_id
                JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=g.workspace_id
                WHERE m.workspace_id=w.id AND m.email=@p3 AND gs.server_id=ws.server_id
                    AND g.permissions&&ARRAY['penalty.read','penalties']
            ))
        )
        """;
    const string VisiblePenalty="""
        (@p4 OR (p.server_id IN (SELECT server_id FROM allowed) AND p.ban_group_id IS NULL)
            OR EXISTS (SELECT 1 FROM station_warning_delivery d WHERE d.warning_id=p.id AND d.server_id IN (SELECT server_id FROM allowed))
            OR EXISTS (SELECT 1 FROM station_ban_group_server gs WHERE gs.group_id=p.ban_group_id AND gs.server_id IN (SELECT server_id FROM allowed))
            OR (p.proposal_id IS NOT NULL AND EXISTS (SELECT 1 FROM allowed)))
        """;

    static string Identity(string raw)
    {
        var player=raw.Trim();
        if(player.Length is <1 or >128||player.Any(char.IsControl))throw new Problem(400,"请输入玩家 UID 或游戏账号");
        return player;
    }

    public static Task<List<Dictionary<string,object?>>> Local(NpgsqlConnection c,Guid server,string game,string player)=>
        Rows(c,PlayerIdentity.ForGame(Identity(player),game),server);

    public static Task<List<Dictionary<string,object?>>> All(NpgsqlConnection c,string player)
    {
        var identity=Identity(player);
        return Rows(c,PlayerIdentity.ClassifiedKey(identity)??identity,null);
    }

    public static async Task<IResult> Archive(HttpContext h)
    {
        var account=(WorkspacePrincipal)h.Items["workspace"]!;
        var c=(NpgsqlConnection)h.Items["connection"]!;
        var q=h.Request.Query;
        var game=await Game(c,account,q);
        var player=Identity(q["player"].ToString());
        player=game==null?PlayerIdentity.ClassifiedKey(player)??player:PlayerIdentity.ForGame(player,game);
        var kind=q["kind"].ToString();
        if(kind is not ("" or "warning" or "ban"))throw new Problem(400,"处罚类型筛选无效");
        DateTime? before=null;
        Guid? beforeId=null;
        if(q.ContainsKey("beforeAt")||q.ContainsKey("beforeId"))
        {
            if(!Guid.TryParse(q["beforeId"],out var id))throw new Problem(400,"档案分页位置无效");
            before=CursorTime(q["beforeAt"]);
            beforeId=id;
        }

        var rows=await Query(c,$"""
            {AllowedServers}
            SELECT p.id,p.player,s.name AS server_name,p.kind,p.original,p.english,p.translation_status,
                CASE WHEN p.server_id IN (SELECT server_id FROM allowed)
                     AND p.proposal_id IS NULL AND p.ban_group_id IS NULL THEN p.server_id END AS local_server,
                p.at,p.expires,p.revoked,p.coop_batch,p.coop_group,p.branch_batch,p.branch_id,p.native_batch IS NOT NULL AS imported,p.proposal_id IS NOT NULL AS global,g.name AS ban_group,
                CASE WHEN @p4 OR p.server_id IN (SELECT server_id FROM allowed)
                    THEN CASE WHEN r.id IS NOT NULL THEN '警告规则自动处置' ELSE a.name END END AS actor_name,
                CASE WHEN @p4 OR p.server_id IN (SELECT server_id FROM allowed) THEN {Revoker} END AS revoker_name,
                CASE WHEN p.kind='warning' AND NOT @p4 THEN (SELECT bool_or(d.counted) FROM station_warning_delivery d
                    WHERE d.warning_id=p.id AND d.server_id IN (SELECT server_id FROM allowed)) END AS counted
            FROM station_visible_penalty p JOIN station_server s ON s.id=p.server_id
            LEFT JOIN station_ban_group g ON g.id=p.ban_group_id LEFT JOIN station_account a ON a.id=p.actor
            LEFT JOIN station_disposition r ON r.id=p.request_id AND r.penalty_id=p.id AND r.server_id=p.server_id
            WHERE p.player=@p6 AND (@p5::text IS NULL OR s.game_kind=@p5)
                AND (@p7::timestamptz IS NULL OR (p.at,p.id)<(@p7::timestamptz,@p8::uuid))
                AND (@p9='' OR p.kind=@p9) AND {VisiblePenalty}
            ORDER BY p.at DESC,p.id DESC LIMIT @p10
            """,account.Role,account.Id,account.Scope,account.Email,(account.Platform||account.Reviewer),game,player,before,beforeId,kind,PageSize+1);
        var next=rows.Count>PageSize?new{at=rows[PageSize-1]["at"],id=rows[PageSize-1]["id"]}:null;
        return Results.Ok(new{scope=Scope(account),rows=rows.Take(PageSize),next});
    }

    public static async Task<IResult> Directory(HttpContext h)
    {
        var account=(WorkspacePrincipal)h.Items["workspace"]!;
        var c=(NpgsqlConnection)h.Items["connection"]!;
        var q=h.Request.Query;
        var game=await Game(c,account,q);
        var prefix=q["q"].ToString().Trim();
        if(prefix.Length>0)prefix=Identity(prefix);
        DateTime? before=null;
        string? beforeGame=null,beforePlayer=null;
        if(q.ContainsKey("beforeAt")||q.ContainsKey("beforeGame")||q.ContainsKey("beforePlayer"))
        {
            before=CursorTime(q["beforeAt"]);
            beforeGame=GameKind(q["beforeGame"]);
            beforePlayer=Identity(q["beforePlayer"].ToString());
        }

        var rows=await Query(c,$"""
            {AllowedServers}, history AS (
                SELECT p.player,s.game_kind,max(p.at) AS at,
                    count(*) FILTER (WHERE p.kind='warning') AS warnings,count(*) FILTER (WHERE p.kind='ban') AS bans
                FROM station_visible_penalty p JOIN station_server s ON s.id=p.server_id
                WHERE (@p5::text IS NULL OR s.game_kind=@p5) AND {VisiblePenalty}
                GROUP BY p.player,s.game_kind
            )
            SELECT player,game_kind,at,warnings,bans,n.nickname FROM history h
            LEFT JOIN LATERAL (
                SELECT nickname FROM station_player_name pn
                WHERE h.game_kind='classified' AND pn.player=h.player
                    AND (@p4 OR pn.server_id IN (SELECT server_id FROM allowed))
                ORDER BY pn.seen DESC,pn.server_id LIMIT 1
            ) n ON true
            WHERE (@p7::timestamptz IS NULL OR (at,game_kind,player)<(@p7::timestamptz,@p8::text,@p9::text))
              AND (starts_with(player,@p6) OR strpos(lower(n.nickname),lower(@p6))>0)
            ORDER BY at DESC,game_kind DESC,player DESC LIMIT @p10
            """,account.Role,account.Id,account.Scope,account.Email,(account.Platform||account.Reviewer),game,prefix,before,beforeGame,beforePlayer,PageSize+1);
        var last=rows.Count>PageSize?rows[PageSize-1]:null;
        var next=last==null?null:new{at=last["at"],game=last["game_kind"],player=last["player"]};
        return Results.Ok(new{scope=Scope(account),rows=rows.Take(PageSize),next});
    }

    static async Task<string?> Game(NpgsqlConnection c,WorkspacePrincipal account,IQueryCollection q)
    {
        if(q["server"].Count>0)
        {
            if(!Guid.TryParse(q["server"],out var server))throw new Problem(400,"无效的逻辑服编号");
            var row=(account.Platform||account.Reviewer)
                ?(await Query(c,"SELECT game_kind FROM station_server WHERE id=@p0",server)).SingleOrDefault()
                :await WorkspaceAdmin.ServerAccess(c,account,server,"player-history",false);
            return row?["game_kind"] as string??throw new Problem(403,"当前范围无权查看该逻辑服档案");
        }
        if(!(account.Platform||account.Reviewer))throw new Problem(403,"请选择已授权的逻辑服");
        return q["game"].Count>0?GameKind(q["game"]):null;
    }

    static string Scope(WorkspacePrincipal account)=>(account.Platform||account.Reviewer)?"site":"workspace";
    static string GameKind(string? kind)=>kind is "classified" or "scpsl"?kind:throw new Problem(400,"游戏类型无效");
    static DateTime CursorTime(string? raw)=>DateTimeOffset.TryParse(raw,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var time)
        ?time.UtcDateTime:throw new Problem(400,"档案分页时间无效");

    static Task<List<Dictionary<string,object?>>> Rows(NpgsqlConnection c,string player,Guid? server)=>Query(c,"""
        SELECT p.id,p.player,p.server_id,s.name AS server_name,p.kind,p.original,p.english,p.translation_status,
            p.at,p.expires,p.revoked,p.coop_batch,p.coop_group,p.branch_batch,p.branch_id,p.native_batch IS NOT NULL AS imported,p.proposal_id IS NOT NULL AS global,g.name AS ban_group,
            CASE WHEN p.server_id=@p1 OR @p1::uuid IS NULL THEN p.actor END AS actor,
            CASE WHEN p.kind='warning' THEN d.counted END AS counted
        FROM station_visible_penalty p JOIN station_server s ON s.id=p.server_id LEFT JOIN station_ban_group g ON g.id=p.ban_group_id
        LEFT JOIN station_warning_delivery d ON d.warning_id=p.id AND d.server_id=@p1
        WHERE p.player=@p0 AND (@p1::uuid IS NULL OR (p.server_id=@p1 AND p.ban_group_id IS NULL) OR d.server_id=@p1 OR
            p.ban_group_id IN (SELECT group_id FROM station_ban_group_server WHERE server_id=@p1) OR
            (p.proposal_id IS NOT NULL AND s.game_kind=(SELECT game_kind FROM station_server WHERE id=@p1)))
        ORDER BY p.at DESC,p.id LIMIT 200
        """,player,server);
}
