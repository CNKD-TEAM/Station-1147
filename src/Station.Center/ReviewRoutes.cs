// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

static class ReviewRoutes
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/me",async(HttpContext h,CancellationToken _)=>{
            var c=Connection(h);
            var id=Actor(h);
            var row=(await Query(c,"""
                SELECT name,
                    EXISTS (SELECT 1 FROM station_reviewer WHERE account_id=@p0) AS reviewer,
                    EXISTS (SELECT 1 FROM station_platform_admin WHERE account_id=@p0) AS platform
                FROM station_account WHERE id=@p0
                """,id)).Single();
            return new{accountId=id,name=row["name"],reviewer=row["reviewer"],platform=row["platform"]};
        });
        app.MapGet("/api/platform/global-bans/sources",async(HttpContext h)=>{
            await RequirePolicyAdmin(h);
            return await Query(Connection(h),"SELECT id,name,game_kind FROM station_server WHERE retired_at IS NULL ORDER BY name,id");
        });
        app.MapPost("/api/platform/global-bans",async(HttpContext h)=>{
            await RequirePolicyAdmin(h);
            GlobalBans.AllowEvidenceBody(h);
            JsonElement body;
            try{body=await JsonSerializer.DeserializeAsync<JsonElement>(h.Request.Body);}
            catch(JsonException){throw new Problem(400,"无效 JSON");}
            if(body.ValueKind!=JsonValueKind.Object)throw new Problem(400,"需要 JSON 对象");
            var server=Input.Id(body,"serverId");
            var c=Connection(h);
            await using var tx=await c.BeginTransactionAsync();
            await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
            await RequirePolicyAdmin(h);
            var result=await GlobalBans.Submit(c,server,Actor(h),"platform",body,h.Connection.RemoteIpAddress?.ToString(),direct:true);
            await tx.CommitAsync();
            return Results.Ok(result);
        });
        app.MapGet("/api/reviews",async(HttpContext h,CancellationToken _)=>{
            var c=Connection(h);await RequireReviewer(h);
            var filter=h.Request.Query["q"].ToString().Trim();
            return await Query(c,"""
                SELECT (SELECT name FROM station_account WHERE id=p.assigned_to AND p.assigned_until>now()) AS handler,
                       p.id,p.source_ban,p.server_id,p.player,p.submitter,p.created,p.status,p.description,
                       p.suggested_seconds,p.review_comment,n.nickname,b.id AS ban_id,b.revoked,
                       b.expires AS final_expires,b.original AS final_reason
                FROM station_proposal p
                LEFT JOIN station_player_name n ON n.server_id=p.server_id AND n.player=p.player
                LEFT JOIN station_penalty b ON b.proposal_id=p.id
                WHERE b.removed_at IS NULL AND (@p0='' OR p.status=@p0)
                    AND (@p1='' OR p.player IN (@p1,@p2) OR strpos(lower(n.nickname),lower(@p1))>0
                        OR p.server_id::text=@p1 OR p.submitter::text=@p1
                        OR p.id::text=lower(@p1) OR b.id::text=lower(@p1))
                    AND (NOT @p3 OR (b.id IS NOT NULL AND b.revoked IS NULL AND (b.expires IS NULL OR b.expires>now())))
                ORDER BY p.created DESC LIMIT 200
                """,h.Request.Query["status"].ToString(),filter,PlayerIdentity.ClassifiedKey(filter),h.Request.Query["activeBan"]=="1");
        });
        app.MapGet("/api/reviews/audit",async(HttpContext h,CancellationToken _)=>{
            await RequireReviewer(h);
            var q=h.Request.Query;
            var text=q["server"].ToString();
            Guid? server=null;
            if(text.Length>0){
                if(!Guid.TryParse(text,out var id))throw new Problem(400,"服务器 ID 无效");
                server=id;
            }
            return Results.Ok(await LogQueries.AuditRows(Connection(h),server,q));
        });
        app.MapGet("/api/reviews/player-history",async(HttpContext h)=>{
            await RequireReviewer(h);
            return Results.Ok(await PlayerHistory.All(Connection(h),h.Request.Query["player"].ToString()));
        });
        app.MapPost("/api/reviews/{id:guid}/claim",async(HttpContext h,Guid id,JsonElement body)=>{
            await RequireReviewer(h);
            var actor=Actor(h);var c=Connection(h);
            var action=Input.Text(body,"action",12);
            if(action is not ("claim" or "release"))throw new Problem(400,"领取操作无效");
            await using var tx=await c.BeginTransactionAsync();
            var proposal=(await Query(c,"""
                SELECT server_id,player,status,submitter,assigned_to,assigned_until,assigned_until>now() AS active
                FROM station_proposal WHERE id=@p0 FOR UPDATE
                """,id)).SingleOrDefault()??throw new Problem(404,"提案不存在");
            if(Equals(proposal["submitter"],actor))throw new Problem(403,"不可领取本人提交的提案");
            if(!Equals(proposal["status"],"Pending"))throw new Problem(409,"已有裁决");
            if(!Equals(proposal["assigned_to"],actor)&&(action=="release"||proposal["active"] is true))
                throw new Problem(409,"此提案由其他审核员处理，请刷新");
            var result=(await Query(c,"""
                UPDATE station_proposal SET assigned_to=CASE WHEN @p1 THEN @p2::uuid END,
                assigned_until=CASE WHEN @p1 THEN now()+interval '30 minutes' END
                WHERE id=@p0 RETURNING id,assigned_to,assigned_until
                """,id,action=="claim",actor)).Single();
            await Audit(c,(Guid)proposal["server_id"]!,actor.ToString(),"reviewer","proposal."+action,
                (string)proposal["player"]!,"",proposal,result,h.Connection.RemoteIpAddress?.ToString());
            await tx.CommitAsync();
            return Results.Ok(result);
        });
        app.MapGet("/api/reviews/{id:guid}",async(HttpContext h,Guid id)=>{
            await RequireReviewer(h);
            var c=Connection(h);
            var detail=(await Query(c,"""
                SELECT p.id,p.source_ban,p.server_id,p.player,p.submitter,p.created,p.status,p.note,p.description,n.nickname,
                       p.suggested_seconds,p.reviewed,p.reviewer,p.review_comment,p.history_snapshot,p.game_log,
                       p.assigned_until, (SELECT name FROM station_account WHERE id=p.assigned_to AND p.assigned_until>now()) AS handler,
                       p.submitter=@p1 AS own,coalesce(p.assigned_to=@p1 AND p.assigned_until>now(),false) AS mine,
                       p.log_status,p.evidence_hash,1+cardinality(p.extra_hashes) AS evidence_count,p.extra_hashes,p.evidence_removed_at,s.name AS server_name,s.game_kind,
                       a.name AS submitter_name,b.id AS ban_id,b.revoked,b.original AS final_reason,b.expires AS final_expires
                FROM station_proposal p JOIN station_server s ON s.id=p.server_id
                LEFT JOIN station_player_name n ON n.player=p.player AND n.server_id=p.server_id
                JOIN station_account a ON a.id=p.submitter LEFT JOIN station_penalty b ON b.proposal_id=p.id
                WHERE p.id=@p0
                """,id,Actor(h))).SingleOrDefault()??throw new Problem(404,"提案不存在");
            detail["audit"]=await Query(c,"""
                SELECT l.seq,l.at,l.operation,l.actor,a.name AS actor_name,l.reason,l.role
                FROM station_audit l LEFT JOIN station_account a ON l.actor=a.id::text
                WHERE l.server_id=@p0 AND l.target=@p1 AND (
                    (l.operation IN ('global.direct','proposal.claim','proposal.release','proposal.submit','proposal.approve','proposal.reject','proposal.logs.failed','evidence.expire')
                        AND l.after_data->>'id'=@p2)
                    OR (l.operation='evidence.upload' AND l.after_data->>'proposal'=@p2)
                    OR (l.operation='proposal.logs' AND l.after_data->>'proposalId'=@p2)
                    OR (l.operation='global.revoke' AND l.after_data->>'proposal_id'=@p2))
                ORDER BY l.seq DESC
                """,detail["server_id"],detail["player"],id.ToString());
            return detail;
        });
        app.MapGet("/api/reviews/{id:guid}/evidence",async(HttpContext h,Guid id)=>{
            await RequireReviewer(h);
            int index=0;
            if(h.Request.Query.TryGetValue("index",out var raw)&&(!int.TryParse(raw,out index)||index is <0 or >9))throw new Problem(400,"截图序号无效");
            var row=(await Query(Connection(h),"""
                SELECT CASE WHEN @p1=0 THEN evidence ELSE extra_images[@p1] END AS evidence,
                       CASE WHEN @p1=0 THEN evidence_mime ELSE extra_mimes[@p1] END AS evidence_mime
                FROM station_proposal WHERE id=@p0 AND @p1<=cardinality(extra_hashes)
                """,id,index)).SingleOrDefault()??throw new Problem(404,"提案不存在");
            h.Response.Headers.XContentTypeOptions="nosniff";
            h.Response.Headers.CacheControl="private, no-store";
            if(row["evidence"]==null)return Results.StatusCode(410);
            return Results.File((byte[])row["evidence"]!,(string)row["evidence_mime"]!);
        });
        app.MapPost("/api/reviews/decision",async(HttpContext h,JsonElement body)=>{
            await RequireReviewer(h);var c=Connection(h);await using var tx=await c.BeginTransactionAsync();
            await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
            var result=await GlobalBans.Review(c,Actor(h),body,h.Connection.RemoteIpAddress?.ToString());
            await tx.CommitAsync();return result;
        });
        app.MapPost("/api/reviews/revoke",async(HttpContext h,JsonElement body)=>{
            await RequireReviewer(h);var c=Connection(h);await using var tx=await c.BeginTransactionAsync();
            var reason=Input.AuditNote(body);var id=Input.Id(body,"banId");
            var row=(await Query(c,"SELECT id,server_id,player,revoked,proposal_id FROM station_penalty WHERE id=@p0 AND proposal_id IS NOT NULL FOR UPDATE",id)).SingleOrDefault()??throw new Problem(404,"全局处罚不存在");
            if(row["revoked"]==null){
                var after=(await Query(c,"UPDATE station_penalty SET revoked=now() WHERE id=@p0 RETURNING revoked",id)).Single();
                await Audit(c,(Guid)row["server_id"]!,Actor(h).ToString(),"reviewer","global.revoke",(string)row["player"]!,reason,row,new{penalty=id,proposal_id=row["proposal_id"],revoked=after["revoked"]},h.Connection.RemoteIpAddress?.ToString());
            }
            await tx.CommitAsync();return Results.Ok(new{id});
        });
        app.MapGet("/api/reviews/settings",async(HttpContext h,CancellationToken _)=>{await RequirePolicyAdmin(h);return(await Query(Connection(h),"SELECT permanent,temporary,appeal_group FROM station_governance_config")).Single();});
        app.MapPost("/api/reviews/settings",async(HttpContext h,JsonElement body)=>{
            await RequirePolicyAdmin(h);var c=Connection(h);await using var tx=await c.BeginTransactionAsync();
            var prior=(await Query(c,"SELECT * FROM station_governance_config FOR UPDATE")).Single();
            var current=(await Query(c,"UPDATE station_governance_config SET permanent=@p0,temporary=@p1,appeal_group=@p2 RETURNING *",Input.Text(body,"permanent"),Input.Text(body,"temporary"),LiveManagement.PublicAppeal(Input.Text(body,"appealGroup",300,false)))).Single();
            await Query(c,"INSERT INTO station_audit(actor,role,operation,reason,before_data,after_data,ip) VALUES(@p0,'reviewer','global.settings',@p1,@p2::jsonb,@p3::jsonb,@p4::inet)",Actor(h).ToString(),Input.AuditNote(body),JsonSerializer.Serialize(prior),JsonSerializer.Serialize(current),h.Connection.RemoteIpAddress?.ToString());
            await tx.CommitAsync();return current;
        });
    }
    static Guid Actor(HttpContext h)=>(Guid)h.Items["account"]!;
    static NpgsqlConnection Connection(HttpContext h)=>(NpgsqlConnection)h.Items["connection"]!;
    static async Task RequireReviewer(HttpContext h){if(!await GlobalBans.Reviewer(Connection(h),Actor(h)))throw new Problem(403,"需要站点审核权限");}
    static async Task RequirePolicyAdmin(HttpContext h){
        if((await Query(Connection(h),"SELECT 1 FROM station_platform_admin WHERE account_id=@p0",Actor(h))).Count==0)
            throw new Problem(403,"需要中心配置权限");
    }
}




