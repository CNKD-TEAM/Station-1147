// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using static Store;

static class LogQueries
{
    // Use the same definition for site logs and per-player history. Old clients default to all.
    static readonly string[] ImportantKinds=["join","leave","kill","death","admin","invulnerable","round","warhead","decontamination","power","native_ban"];
    internal static string[] SelectedKinds(IQueryCollection query)=>Text(query,"view",16) switch {
        "" or "all"=>[],
        "important"=>ImportantKinds,
        _=>throw new Problem(400,"未知的游戏日志视图")
    };

    // Older plugins reported the same kill from both viewpoints. Retain these rows on disk and show one timeline entry.
    const string UniqueEvent="""
        NOT (e.kind='death' AND e.other_player IS NOT NULL AND e.player<>e.other_player AND EXISTS (
            SELECT 1 FROM station_game_event counterpart WHERE counterpart.server_id=e.server_id AND counterpart.boot=e.boot
                AND counterpart.ordinal=e.ordinal+1 AND counterpart.at=e.at AND counterpart.kind='kill'
                AND counterpart.player=e.other_player AND counterpart.other_player=e.player
        ))
        """;

    public static async Task<IResult> WorkspaceGame(HttpContext h)
    {
        var account=(WorkspacePrincipal)h.Items["workspace"]!;
        var c=(NpgsqlConnection)h.Items["connection"]!;
        var q=h.Request.Query;
        var full=account.Platform||account.Reviewer;
        var servers=await Query(c,"""
            SELECT s.id,s.name FROM station_server s WHERE (@p0 OR station_operable(s.id)) AND s.game_kind='classified' AND (@p0 OR EXISTS (
                SELECT 1 FROM station_workspace_server ws JOIN station_workspace w ON w.id=ws.workspace_id
                WHERE ws.server_id=s.id AND ((@p1='owner' AND w.owner_id=@p2) OR (@p1='member' AND w.id=@p3 AND EXISTS (
                    SELECT 1 FROM station_workspace_member m JOIN station_workspace_group g ON g.id=m.group_id AND g.workspace_id=m.workspace_id
                    JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=g.workspace_id
                    WHERE m.workspace_id=w.id AND m.email=@p4 AND gs.server_id=s.id AND g.permissions&&ARRAY['audit','audit.read']
                )))
            )) ORDER BY s.name,s.id
            """,full,account.Role,account.Id,account.Scope,account.Email);
        var ids=servers.Select(row=>(Guid)row["id"]!).ToArray();
        if(!full&&ids.Length==0)throw new Problem(403,"没有可查阅游戏日志的逻辑服");
        var filter=Text(q,"server",36);
        if(filter.Length>0&&(!Guid.TryParse(filter,out var server)||!ids.Contains(server)))throw new Problem(403,"无权查看该逻辑服日志");
        var scoped=filter.Length==0?ids:[Guid.Parse(filter)];
        var rows=await GameRows(c,scoped,"classified",q);
        return Results.Ok(new{rows=rows.Take(100),next=rows.Count>100?rows[99]["id"]:null,servers,importantKinds=ImportantKinds,scope=full?"site":"workspace"});
    }

    public static async Task<object> Game(NpgsqlConnection c, Guid server, string game, IQueryCollection q)
    {
        var rows=await GameRows(c,[server],game,q);
        var status=(await Query(c,"SELECT events_dropped,seen FROM station_live WHERE server_id=@p0",server)).SingleOrDefault();
        return new { rows=rows.Take(100), next=rows.Count>100?rows[99]["id"]:null, status };
    }

    static Task<List<Dictionary<string,object?>>> GameRows(NpgsqlConnection c,Guid[] servers,string game,IQueryCollection q)
    {
        long cursor=Cursor(q);
        string kind=Text(q,"kind",32),player=Text(q,"player",128);
        if(player.Length>0)player=PlayerIdentity.ForGame(player,game);
        if(kind.Length>0&&!EventIngest.EventKind(kind))throw new Problem(400,"不支持的事件类型");
        return Query(c,$"""
            SELECT e.id,e.at,e.received,e.kind,e.player,e.other_player,e.boot,e.state,s.name AS server_name,
                n.nickname,o.nickname AS other_nickname
            FROM station_game_event e JOIN station_server s ON s.id=e.server_id
            LEFT JOIN station_player_name n ON n.server_id=e.server_id AND n.player=e.player
            LEFT JOIN station_player_name o ON o.server_id=e.server_id AND o.player=e.other_player
            WHERE e.server_id=ANY(@p0) AND (@p2='' OR e.kind=@p2) AND (@p3='' OR e.player=@p3 OR e.other_player=@p3)
              AND (cardinality(@p7::text[])=0 OR e.kind=ANY(@p7))
              AND (@p1=9223372036854775807 OR (e.at,e.id)<(
                SELECT anchor.at,anchor.id FROM station_game_event anchor WHERE anchor.id=@p1 AND anchor.server_id=ANY(@p0)
              ))
              AND (@p4::timestamptz IS NULL OR e.at>=@p4::timestamptz) AND (@p5::timestamptz IS NULL OR e.at<@p5::timestamptz)
              AND (@p6='' OR strpos(lower(n.nickname),lower(@p6))>0 OR strpos(lower(o.nickname),lower(@p6))>0)
              AND {UniqueEvent} ORDER BY e.at DESC,e.id DESC LIMIT 101
            """,servers,cursor,kind,player,Date(q,"from"),Date(q,"to"),Text(q,"nickname",80),SelectedKinds(q));
    }

    public static Task<List<Dictionary<string,object?>>> Evidence(NpgsqlConnection c,Guid server,string player)=>Query(c,$"""
        SELECT e.id,e.at,e.kind,e.player,e.other_player,e.state,n.nickname,o.nickname AS other_nickname FROM station_game_event e
        LEFT JOIN station_player_name n ON n.server_id=e.server_id AND n.player=e.player
        LEFT JOIN station_player_name o ON o.server_id=e.server_id AND o.player=e.other_player
        WHERE e.server_id=@p0 AND (e.player=@p1 OR e.other_player=@p1) AND e.at>=now()-interval '2 hours'
            AND {UniqueEvent} ORDER BY e.at DESC,e.id DESC LIMIT 100
        """,server,player);

    public static async Task<List<Dictionary<string,object?>>> AuditRows(NpgsqlConnection c, Guid? server, IQueryCollection q, int limit=200,Guid? workspace=null)
    {
        var target=Text(q,"player",128);
        var from=Date(q,"from");var to=Date(q,"to");
        if(from>=to)throw new Problem(400,"开始时间需要早于结束时间");
        var serial=Text(q,"seq",20);
        if(serial.Length>0 && (!long.TryParse(serial,out var n)||n<1))throw new Problem(400,"记录编号无效");
        return await Query(c,"""
            SELECT log.seq,log.at,log.server_id,log.workspace_id,log.actor,a.name AS actor_name,s.name AS server_name,
                log.role,log.operation,log.target,log.reason,log.before_data,log.after_data,host(log.ip) AS ip,n.nickname
            FROM station_audit log LEFT JOIN station_server s ON s.id=log.server_id
            LEFT JOIN station_player_name n ON n.server_id=log.server_id AND n.player=log.target
            LEFT JOIN station_account a ON a.id=CASE WHEN log.actor ~* '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$' THEN log.actor::uuid END
            WHERE (@p0::uuid IS NULL OR log.server_id=@p0::uuid) AND log.seq<@p1 AND (@p2='' OR log.operation=@p2)
              AND (@p3='' OR log.actor=@p3 OR strpos(lower(a.name),lower(@p3))>0)
              AND (@p4='' OR log.target=@p4 OR (s.game_kind='classified' AND log.target=@p9))
              AND (@p10='' OR log.seq::text=@p10)
              AND (@p5::timestamptz IS NULL OR log.at>=@p5::timestamptz) AND (@p6::timestamptz IS NULL OR log.at<@p6::timestamptz)
              AND (@p8::uuid IS NULL OR log.server_id IS NULL OR station_operable(log.server_id))
              AND (@p8::uuid IS NULL OR log.workspace_id=@p8 OR (log.workspace_id IS NULL AND
                (log.server_id IN (SELECT server_id FROM station_workspace_server WHERE workspace_id=@p8) OR
                 (log.server_id IS NULL AND log.role='workspace-owner' AND log.operation LIKE 'workspace.%' AND log.reason='服主管理范围 '||@p8::uuid::text))))
            ORDER BY log.seq DESC LIMIT @p7
            """,server,Cursor(q),Text(q,"kind",100),Text(q,"actor",128),target,from,to,limit,workspace,PlayerIdentity.ClassifiedKey(target),serial);
    }

    public static async Task<IResult> Export(NpgsqlConnection c, Guid server, Guid actor, string role, HttpContext context)
    {
        var rows=await AuditRows(c,server,context.Request.Query,1001);
        if(rows.Count>1000)throw new Problem(409,"本次结果超过 1000 条，请缩小时间范围");
        var data=JsonSerializer.SerializeToUtf8Bytes(new { server, created=DateTime.UtcNow, rows });
        string sha=Convert.ToHexString(SHA256.HashData(data));
        await Audit(c,server,actor.ToString(),role,"audit.export",null,"导出当前筛选的审查日志",null,new{sha,records=rows.Count},context.Connection.RemoteIpAddress?.ToString());
        context.Response.Headers["X-Content-SHA256"]=sha;
        return Results.File(data,"application/json","station-audit-"+server.ToString("N")+".json");
    }

    static long Cursor(IQueryCollection q)
    {
        var value=Text(q,"before",20);
        if(value.Length==0)return long.MaxValue;
        if(!long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out long id)||id<1)throw new Problem(400,"分页编号无效");
        return id;
    }

    static string Text(IQueryCollection q,string key,int limit)
    {
        string value=q[key].ToString().Trim();
        if(value.Length>limit)throw new Problem(400,"筛选项过长");
        return value;
    }

    static DateTime? Date(IQueryCollection q,string key)
    {
        var value=Text(q,key,40);
        if(value.Length==0)return null;
        if(!DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var date))
            throw new Problem(400,"时间筛选格式无效");
        return date.UtcDateTime;
    }
}

