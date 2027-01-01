// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using static Store;

static partial class WorkspaceAdmin
{
    static void MapCommunity(WebApplication app, RouteGroupBuilder routes)
    {
        routes.MapGet("/community",(Func<HttpContext,Task<IResult>>)CommunityOverview);
        routes.MapPost("/community",CommunityChange);
        routes.MapPost("/penalty-remove",RemovePenalty);
        routes.MapPost("/ban-appeal",async Task<IResult> (HttpContext h)=>{return await SubmitBanAppeal(h,await GlobalBans.ReadAppeal(h));});
        routes.MapGet("/appeal-image/{id:guid}/{index:int}",AppealImage);
        routes.MapGet("/ban-appeals",(Func<HttpContext,Task<IResult>>)MyBanAppeals);
        app.MapPost("/bot/v1/query",ChatRead).RequireRateLimiting("chat-address");
    }

    static async Task<List<Dictionary<string,object?>>> Rank(NpgsqlConnection c,Guid server,int days,Guid[]? allowed=null)
    {
        if(days is <1 or >365)throw new Problem(400,"统计范围为 1 至 365 天");
        return await Query(c,"""
            WITH candidates AS (
                SELECT @p0::uuid AS id UNION SELECT dest FROM station_branch_peers WHERE source=@p0 AND 'hours'=ANY(features)
            ), scope AS (
                SELECT id FROM candidates WHERE station_operable(id) AND (@p2::uuid[] IS NULL OR id=ANY(@p2))
            ), roster AS (
                SELECT DISTINCT ON (player) player,label,server_id FROM station_staff_hours WHERE server_id IN(SELECT id FROM scope)
                ORDER BY player,(server_id=@p0) DESC,server_id
            ), events AS (
                SELECT e.server_id,e.player,e.kind,e.at,e.boot,e.ordinal,
                       lead(kind) OVER w AS following,lead(at) OVER w AS stop,lead(ordinal) OVER w AS next_ord
                FROM station_game_event e JOIN roster r USING(player)
                WHERE e.server_id IN(SELECT id FROM scope) AND e.kind IN ('join','leave')
                WINDOW w AS (PARTITION BY e.server_id,e.player,e.boot ORDER BY ordinal)
            ), spans AS (
                -- Older boots can end without a leave. Only use this player's own evidence.
                SELECT e.player,greatest(e.at,now()-make_interval(days=>@p1)) AS start_at,
                    least(now(),CASE WHEN e.following='leave' THEN e.stop ELSE coalesce((
                        SELECT max(a.at) FROM station_game_event a
                        WHERE a.server_id=e.server_id AND a.boot=e.boot
                            AND (a.player=e.player OR a.other_player=e.player)
                            AND a.ordinal>e.ordinal AND (e.next_ord IS NULL OR a.ordinal<e.next_ord)
                    ),e.at) END) AS end_at
                FROM events e WHERE e.kind='join' AND (e.stop IS NULL OR e.stop>now()-make_interval(days=>@p1))
                -- A later event must not bridge separate heartbeat windows on a missing leave.
                AND (e.following='leave' OR NOT EXISTS (
                    SELECT FROM station_presence p WHERE p.server_id=e.server_id AND p.boot=e.boot
                      AND p.player=e.player AND p.started BETWEEN e.at AND e.at+interval '25 seconds'
                      AND (e.stop IS NULL OR p.started<e.stop)
                ))
                UNION ALL
                SELECT p.player,greatest(p.started,now()-make_interval(days=>@p1)),least(p.confirmed,now())
                FROM station_presence p JOIN roster r USING(player)
                WHERE p.server_id IN(SELECT id FROM scope) AND p.confirmed>now()-make_interval(days=>@p1)
            ), merged AS (
                SELECT player,range_agg(tstzrange(start_at,end_at,'[)')) AS periods
                FROM spans WHERE end_at>start_at GROUP BY player
            )
            SELECT split_part(r.player,'@',1) AS uid,r.label,n.nickname,r.server_id=@p0 AS local_entry,
                coalesce((SELECT floor(sum(extract(epoch FROM upper(t)-lower(t))))::bigint FROM unnest(m.periods) t),0) AS seconds
            FROM roster r LEFT JOIN merged m USING(player)
            LEFT JOIN station_player_name n ON n.server_id=@p0 AND n.player=r.player
            ORDER BY seconds DESC,uid
            """,server,days,allowed);
    }

    static async Task<IResult> ChatRead(HttpContext h,NpgsqlDataSource db,JsonElement body)
    {
        h.Response.Headers.CacheControl="no-store";
        var auth=h.Request.Headers.Authorization.ToString();
        if(!auth.StartsWith("Bearer ") || auth.Length is <70 or >90)return Results.Unauthorized();
        try{
            var cmd=Input.Text(body,"command",20);
            if(cmd is not ("servers" or "status" or "players" or "rank" or "round"))return Results.BadRequest();
            await using var c=await db.OpenConnectionAsync();
            var result=await Query(c,"""
                SELECT s.id,s.name,l.seen>now()-interval '20 seconds' AS online,
                    l.game_state->>'round' AS round
                FROM station_owner_api_key k
                JOIN station_account a ON a.id=k.issuer AND a.disabled_at IS NULL
                JOIN station_workspace_login wl ON wl.id=k.issuer AND wl.owner_enabled
                JOIN station_workspace w ON w.id=k.workspace_id AND w.owner_id=k.issuer
                LEFT JOIN station_workspace_server ws ON ws.workspace_id=w.id
                LEFT JOIN station_server s ON s.id=ws.server_id AND station_operable(s.id) AND s.retired_at IS NULL AND s.game_kind='classified'
                LEFT JOIN station_live l ON l.server_id=s.id
                WHERE k.digest=@p0 ORDER BY s.name,s.id
                """,Digest(auth[7..]));
            if(result.Count==0)return Results.Unauthorized();
            var servers=result.Where(s=>s["id"]!=null).ToArray();
            if(cmd=="servers")return Results.Ok(new{servers=servers.Select(s=>new{id=s["id"],name=s["name"],online=s["online"] is true})});
            var server=Input.Id(body,"server");
            var item=servers.SingleOrDefault(s=>Equals(s["id"],server));
            if(item==null)return Results.NotFound();
            var id=(Guid)item["id"]!;
            var name=item["name"];
            if(cmd=="rank"){
                int days=body.TryGetProperty("days",out var n)&&n.ValueKind==JsonValueKind.Number&&n.TryGetInt32(out var d)?d:7;
                var rows=await Rank(c,id,days);
                return Results.Ok(new{name,days,total=rows.Count,rows=rows.Take(25).Select(x=>new{label=x["label"],nickname=x["nickname"],seconds=x["seconds"]})});
            }
            if(item["online"] is not true)return Results.Ok(new{name,online=false});
            var players=await Query(c,"""
                SELECT t->>'Name' AS nickname, r.player IS NOT NULL AS staff
                FROM station_live l CROSS JOIN LATERAL jsonb_array_elements(l.roster) t
                LEFT JOIN station_staff_hours r ON r.server_id=l.server_id AND r.player=t->>'Identity'
                WHERE l.server_id=@p0 AND l.seen>now()-interval '20 seconds'
                """,id);
            return Results.Ok(new{name,online=true,round=item["round"],count=players.Count,
                players=cmd=="round"?null:players});
        }catch(Problem){return Results.BadRequest();}
    }

    static async Task<IResult> OwnerKey(HttpContext h,string action,JsonElement body=default)
    {
        var c=Connection(h);var user=Account(h);
        if(user.Role!="owner"||user.Platform)throw new Problem(403,"请使用服主账号管理 API Key");
        await using var tx=await c.BeginTransactionAsync();
        var owner=(await Query(c,"""
            SELECT w.id FROM station_workspace w JOIN station_workspace_login l ON l.id=w.owner_id AND l.owner_enabled
            JOIN station_account a ON a.id=w.owner_id AND a.disabled_at IS NULL
            WHERE w.owner_id=@p0 FOR UPDATE OF w
            """,user.Id)).SingleOrDefault()??throw new Problem(403,"无可用的服主空间");
        var space=(Guid)owner["id"]!;
        var existing=(await Query(c,"SELECT id,suffix,created FROM station_owner_api_key WHERE issuer=@p0 AND workspace_id=@p1",user.Id,space)).SingleOrDefault();
        if(action=="keys")return Results.Ok(existing==null?Array.Empty<object>():new object[]{existing});
        if(action=="key.create"){
            if(existing!=null)throw new Problem(409,"已经有一把有效的 Key，请刷新后使用重置");
        }else if(existing==null||!Equals(existing["id"],Input.Id(body,"key")))
            throw new Problem(409,"Key 已变化，请刷新后再试");
        var old=existing?["id"];
        if(existing!=null)await Query(c,"DELETE FROM station_owner_api_key WHERE issuer=@p0 AND id=@p1",user.Id,old);
        Guid? next=null;string? raw=null;
        if(action!="key.revoke"){
            next=Guid.NewGuid();
            raw="owner_"+Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await Query(c,"""
                INSERT INTO station_owner_api_key(issuer,workspace_id,id,digest,suffix)
                VALUES(@p0,@p1,@p2,@p3,@p4)
                """,user.Id,space,next,Digest(raw),raw[^6..]);
        }
        await WriteAudit(c,user,h,space,"community."+action,old,next);
        await tx.CommitAsync();
        return Results.Ok(new{key=raw,id=next});
    }

    static async Task<IResult> CommunityOverview(HttpContext h)
    {
        var c=Connection(h);var user=Account(h);
        var q=h.Request.Query;
        if(q["view"]=="keys")return await OwnerKey(h,"keys");
        if(q["view"]=="spaces"){
            if(!user.Platform)throw new Problem(403,"仅中心管理员可以添加跨空间成员");
            return Results.Ok(await Query(c,"""
                SELECT w.id,w.name,a.name AS owner,g.id AS team,g.name AS team_name,g.priority
                FROM station_workspace w JOIN station_account a ON a.id=w.owner_id
                JOIN station_workspace_login l ON l.id=a.id AND l.owner_enabled
                LEFT JOIN station_workspace_group g ON g.workspace_id=w.id
                WHERE a.disabled_at IS NULL ORDER BY w.name,w.id,g.priority,g.name
                """));
        }
        bool banAccess=q["view"]=="bans" || q["view"]=="servers" && q["for"]=="bans";
        var servers=await Query(c,"""
            SELECT s.id,s.name,s.game_kind,b.id AS branch_id,b.name AS branch_name FROM station_server s
            LEFT JOIN station_branch_member bm ON bm.server_id=s.id
            LEFT JOIN station_branch b ON b.id=bm.branch_id
            LEFT JOIN station_workspace_server ws ON ws.server_id=s.id
            LEFT JOIN station_workspace w ON w.id=ws.workspace_id
            WHERE station_operable(s.id) AND s.retired_at IS NULL AND (@p0 OR (@p1='owner' AND w.owner_id=@p2) OR
                (@p1='member' AND w.id=@p3 AND EXISTS(
                    SELECT FROM station_authorized_account aa WHERE aa.server_id=s.id AND aa.account=@p2
                    AND (@p4 OR aa.permissions && ARRAY['penalty.read','penalties']::text[] OR (@p5 AND 'appeal.submit'=ANY(aa.permissions))))))
            ORDER BY s.name,s.id
            """,user.Platform,user.Role,user.Id,user.Scope,q["view"]=="requests" || q["view"]=="rank" || q["view"]=="servers"&&q["for"]=="staffRank",banAccess);
        if(q["view"]=="servers")return Results.Ok(servers);
        Guid[]? groupServers=null;
        if(q["view"]=="bans"&&Guid.TryParse(q["branch"],out var branch))
            groupServers=servers.Where(r=>Equals(r["branch_id"],branch)).Select(r=>(Guid)r["id"]!).ToArray();
        Guid id;
        if(groupServers!=null){
            if(groupServers.Length==0)throw new Problem(403,"该分服组没有可查看的逻辑服");
            id=groupServers[0];
        }else if(!Guid.TryParse(q["server"],out id)||!servers.Any(x=>Equals(x["id"],id)))throw new Problem(403,"无权查看此服");
        if(q["view"]=="requests")return Results.Ok(await Query(c,"""
            SELECT r.account,a.name,split_part(r.player,'@',1) AS uid
            FROM station_staff_request r JOIN station_account a ON a.id=r.account
            JOIN station_workspace_server w USING(server_id,workspace_id)
            JOIN station_authorized_account p USING(server_id,account)
            WHERE r.server_id=@p0 AND (@p1 OR r.account=@p2) ORDER BY a.name
            """,id,user.Platform||user.Role=="owner",user.Id));
        if(q["view"]=="bans"){
            var scope=groupServers??[id];
            bool appealsOnly=false;
            if(!user.Platform)foreach(var sid in scope){
                if(await ServerAccess(c,user,sid,"penalties",false)!=null)continue;
                if(await ServerAccess(c,user,sid,"ban-appeal",true)==null)throw new Problem(403,"没有查看处罚权限");
                appealsOnly=true;
            }
            var search=q["q"].ToString().Trim();
            if(search.Length>128)throw new Problem(400,"搜索词过长");
            var exact=q["uid"].ToString().Trim();
            if(exact.Length>32||exact.Any(c=>!char.IsAsciiDigit(c)))throw new Problem(400,"请填写完整 UID");
            int page=int.TryParse(q["page"],out var p)?Math.Clamp(p,0,100000):0;
            // First collapse synchronized copies of one action. Then summarize repeated
            // equivalent active branch bans, retaining every independent revocation target.
            var rows=await Query(c,$"""
                WITH visible AS (
                    SELECT p.id,p.player,n.nickname,p.original,p.at,p.expires,p.revoked,a.name AS actor_name,p.actor,
                      a.token_hash=@p5 AS native_ban,
                      CASE WHEN a.token_hash<>@p5 THEN NULL
                           WHEN origin.penalty_id IS NULL THEN 'legacy'
                           WHEN origin.outcome IS NOT NULL THEN origin.outcome
                           WHEN src.expires<=now() THEN 'expired'
                           WHEN ow.server_id IS NULL THEN 'detached'
                           WHEN src.revoked IS NULL THEN 'active'
                           WHEN NOT EXISTS(SELECT FROM station_branch_active a WHERE a.id=src.branch_id AND a.server_id=origin.server_id
                             AND a.features @> ARRAY['bans','native_bans']) THEN 'detached'
                           WHEN NOT EXISTS(SELECT FROM station_live l WHERE l.server_id=origin.server_id AND l.seen>now()-interval '30 seconds') THEN 'offline'
                           WHEN src.revoked<now()-interval '60 seconds' THEN 'overdue'
                           ELSE 'pending' END AS native_release,
                      CASE WHEN origin.server_id=ANY(@p0) THEN origin.server_id END AS source_id,
                      CASE WHEN origin.server_id=ANY(@p0) THEN origin.attempt_id END AS release_attempt,
                      origin.confirmed_at AS release_confirmed,
                      {PlayerHistory.Revoker} AS revoker_name,p.coop_batch,p.coop_group,p.branch_batch,p.branch_id,p.proposal_id,p.ban_group_id,
                      dest.name AS server_name,dest.id AS server_id,coalesce(p.branch_batch,p.id) AS batch,
                      CASE WHEN p.revoked IS NOT NULL THEN 'revoked' WHEN p.expires<=now() THEN 'expired' ELSE 'active' END AS state
                    FROM station_server dest JOIN station_server s ON s.game_kind=dest.game_kind
                    JOIN station_visible_penalty p ON p.server_id=s.id AND p.kind='ban'
                    JOIN station_account a ON a.id=p.actor
                    LEFT JOIN station_native_ban_origin origin ON origin.penalty_id=p.branch_batch
                    LEFT JOIN station_penalty src ON src.id=origin.penalty_id
                    LEFT JOIN station_workspace_server ow ON ow.server_id=origin.server_id AND ow.workspace_id=origin.workspace_id
                    LEFT JOIN station_player_name n ON n.server_id=dest.id AND n.player=p.player
                    WHERE dest.id=ANY(@p0) AND station_operable(dest.id) AND (NOT @p4 OR p.proposal_id IS NOT NULL) AND
                       (@p6='' OR split_part(p.player,'@',1)=@p6) AND
                       ((p.server_id=dest.id AND p.ban_group_id IS NULL) OR p.proposal_id IS NOT NULL
                        OR EXISTS(SELECT FROM station_ban_group_server b WHERE b.group_id=p.ban_group_id AND b.server_id=dest.id))
                ), copies AS (
                    SELECT v.*,array_agg(server_name) OVER w AS affected,array_agg(server_id) OVER w AS targets,
                       max(nickname) OVER w AS display_name,row_number() OVER w AS rn
                    FROM visible v WINDOW w AS (PARTITION BY batch,state,expires,player,original,actor ORDER BY server_id
                       ROWS BETWEEN UNBOUNDED PRECEDING AND UNBOUNDED FOLLOWING)
                ), actions AS (
                    SELECT *,CASE WHEN @p6='' AND state='active' AND branch_batch IS NOT NULL THEN coalesce(branch_id,batch) ELSE batch END AS bucket
                    FROM copies WHERE rn=1 AND (@p2='' OR state=@p2)
                    AND (@p1='' OR strpos(lower(concat_ws(' ',player,display_name,original,actor_name)),lower(@p1))>0)
                ), grouped AS (
                    SELECT x.*,row_number() OVER w AS pos,
                      jsonb_agg(jsonb_build_object('id',id,'server',server_id,'at',at)) OVER w AS records
                    FROM actions x WINDOW w AS (PARTITION BY bucket,targets,player,actor,original,state,expires ORDER BY at DESC,id
                       ROWS BETWEEN UNBOUNDED PRECEDING AND UNBOUNDED FOLLOWING)
                )
                SELECT id,player,display_name AS nickname,original,at,expires,revoked,actor_name,revoker_name,
                  coop_batch,coop_group,branch_batch,branch_id,proposal_id,ban_group_id,affected,records,server_id,native_ban,native_release,
                  source_id,release_attempt,release_confirmed,state,
                  CASE WHEN @p6<>'' THEN count(*) FILTER (WHERE state='active') OVER () END AS active_count
                FROM grouped WHERE pos=1 ORDER BY (@p6<>'' AND state='active') DESC,at DESC,id LIMIT 31 OFFSET @p3
                """,scope,search,appealsOnly?"active":q["status"].ToString(),page*30,appealsOnly||q["global"]=="1",NativeBanSync.ActorMarker,exact);
            foreach(var row in rows)row["records"]=JsonSerializer.Deserialize<JsonElement>((string)row["records"]!);
            return Results.Ok(new{rows=rows.Take(30),more=rows.Count>30,
                branchStamp=groupServers==null?await BranchStamp(c,id):"",
                branches=groupServers==null?await BranchBanNames(c,id):Array.Empty<string>()});
        }
        if(q["view"]!="rank")throw new Problem(400,"未知的查询类型");
        var allowed=user.Role=="member"?servers.Where(x=>Equals(x["game_kind"],"classified")).Select(x=>(Guid)x["id"]!).ToArray():null;
        if(allowed!=null&&!allowed.Contains(id))throw new Problem(403,"无权查看此服排行");
        return Results.Ok(await Rank(c,id,int.TryParse(q["days"],out var days)?days:7,allowed));
    }

    static async Task<IResult> CommunityChange(HttpContext h,JsonElement body)
    {
        h.Response.Headers.CacheControl="no-store";
        var c=Connection(h);var user=Account(h);
        var action=Input.Text(body,"action",20);
        if(action is "key.create" or "key.reset" or "key.revoke")return await OwnerKey(h,action,body);
        var id=Input.Id(body,"server");
        var ip=h.Connection.RemoteIpAddress?.ToString();
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        if(action=="apply"){
            var player=PlayerIdentity.ForGame(Input.Text(body,"player",32),"classified");
            if(user.Role!="member"||(await Query(c,"""
                INSERT INTO station_staff_request(server_id,account,workspace_id,player)
                SELECT s.id,aa.account,w.workspace_id,@p3 FROM station_server s
                JOIN station_workspace_server w ON w.server_id=s.id
                JOIN station_authorized_account aa ON aa.server_id=s.id
                WHERE s.id=@p0 AND station_operable(s.id) AND aa.account=@p1 AND w.workspace_id=@p2
                    AND s.game_kind='classified' AND s.retired_at IS NULL
                ON CONFLICT(server_id,account) DO UPDATE SET player=excluded.player,workspace_id=excluded.workspace_id
                RETURNING player
                """,id,user.Id,user.Scope,player)).Count!=1)throw new Problem(403,"无权提交该服 UID");
            await Audit(c,id,user.Id.ToString(),user.Role,"community.apply",player,"",null,null,ip);
            await tx.CommitAsync();
            return Results.Ok();
        }
        var s=(await Query(c,"""
            SELECT s.game_kind,w.id AS workspace FROM station_server s LEFT JOIN station_workspace_server ws ON ws.server_id=s.id
            LEFT JOIN station_workspace w ON w.id=ws.workspace_id
            WHERE s.id=@p0 AND station_operable(s.id) AND s.retired_at IS NULL AND (@p1 OR (@p2='owner' AND w.owner_id=@p3))
            """,id,user.Platform,user.Role,user.Id)).SingleOrDefault()??throw new Problem(403,"没有管理权限");
        var game=(string)s["game_kind"]!;
        var space=user.Platform?null:s["workspace"];
        string target="",note="";
        object response=new{ok=true};
        object? detail=null;
        switch(action){
            case "approve":case "decline":{
                var member=Input.Id(body,"account");
                target=PlayerIdentity.ForGame(Input.Text(body,"player",32),"classified");
                if((await Query(c,"""
                    DELETE FROM station_staff_request r WHERE server_id=@p0 AND account=@p1 AND player=@p2
                    AND workspace_id=@p3 AND EXISTS(SELECT FROM station_authorized_account a
                        WHERE a.server_id=r.server_id AND a.account=r.account) RETURNING player
                    """,id,member,target,s["workspace"])).Count==0)throw new Problem(409,"申请已变更，请刷新");
                if(action=="approve")await Query(c,"""
                    INSERT INTO station_staff_hours(server_id,player,label)
                    SELECT @p0,@p1,left(name,48) FROM station_account WHERE id=@p2
                    ON CONFLICT(server_id,player) DO NOTHING
                    """,id,target,member);
                detail=new{member};
                break;
            }
            case "track":case "untrack":{
                if(game!="classified")throw new Problem(400,"该游戏暂不支持 UID 时长");
                target=PlayerIdentity.ForGame(Input.Text(body,"player",32),game);
                note=Input.Text(body,"label",48,false).Trim();
                if(action=="track")await Query(c,"""
                    INSERT INTO station_staff_hours(server_id,player,label) VALUES(@p0,@p1,@p2)
                    ON CONFLICT(server_id,player) DO UPDATE SET label=excluded.label
                    """,id,target,note);
                else await Query(c,"DELETE FROM station_staff_hours WHERE server_id=@p0 AND player=@p1",id,target);
                break;
            }
            case "ban.retry":{
                var penalty=Input.Id(body,"penaltyId");
                var last=Input.Id(body,"attempt");
                var attempt=Guid.NewGuid();
                note=Input.Text(body,"reason",300);
                var changed=await Query(c,"""
                    UPDATE station_native_ban_origin o SET attempt_id=@p3,outcome=NULL,confirmed_at=NULL,
                        sent_at=NULL,sent_boot=NULL,deliveries=0
                    FROM station_penalty p,station_workspace_server ws,station_live l,station_branch_active b
                    WHERE o.server_id=@p0 AND o.penalty_id=@p1 AND o.attempt_id=@p2 AND o.outcome='failed'
                        AND p.id=o.penalty_id AND p.server_id=o.server_id AND p.id=p.branch_batch
                        AND p.revoked IS NOT NULL AND p.expires>now()
                        AND ws.server_id=o.server_id AND ws.workspace_id=o.workspace_id
                        AND l.server_id=o.server_id AND l.seen>now()-interval '30 seconds'
                        AND b.id=p.branch_id AND b.server_id=o.server_id AND b.features @> ARRAY['bans','native_bans']
                    RETURNING p.player
                    """,id,penalty,last,attempt);
                if(changed.Count!=1)throw new Problem(409,"请核对来源服在线状态、分组和最近回执。仅保存失败的原生记录可重试。");
                target=(string)changed[0]["player"]!;
                detail=new{penalty,prior=last,outcome="failed",attempt};
                break;
            }
            case "ban.create":case "ban.revoke":{
                if(!user.Platform)throw new Problem(403,"仅限中心管理员");
                target=PlayerIdentity.ForGame(Input.Text(body,"player",128),game);
                note=Input.Text(body,"reason",500);
                await WorkspacePermissions.CheckTarget(c,id,user.Id,"platform",target,true);
                var penalty=action=="ban.create"?Guid.NewGuid():Input.Id(body,"penaltyId");
                if(action=="ban.create"){
                    await VerifyBranchScope(c,id,body);
                    var seconds=PenaltyTime.Parse(Input.Text(body,"duration",64));
                    if((await Query(c,"""
                        INSERT INTO station_penalty(id,server_id,actor,request_id,player,kind,original,expires,translation_status)
                        VALUES(@p0,@p1,@p2,@p6,@p3,'ban',@p4,now()+@p5::int*interval '1 second','off')
                        ON CONFLICT(server_id,actor,request_id) DO NOTHING RETURNING id
                        """,penalty,id,user.Id,target,note,seconds,Input.Id(body,"requestId"))).Count==0)
                        throw new Problem(409,"请勿重复提交封禁");
                }else if((await Query(c,"""
                    UPDATE station_penalty SET revoked=now() WHERE server_id=@p0 AND id=@p1 AND player=@p2
                    AND kind='ban' AND proposal_id IS NULL AND ban_group_id IS NULL AND revoked IS NULL RETURNING id
                    """,id,penalty,target)).Count==0)throw new Problem(409,"未找到可解除的本服封禁");
                await BranchBan(c,user,id,user.Id,penalty,target,note,ip,action=="ban.revoke");
                detail=new{penalty};break;
            }
            default:throw new Problem(400,"无效操作");
        }
        await Audit(c,id,user.Id.ToString(),user.Role,action.StartsWith("ban.")?action:"community."+action,target,note,null,detail,ip);
        await tx.CommitAsync();return Results.Ok(response);
    }

}
