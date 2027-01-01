// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

static class AppealRoutes
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/appeals", async (HttpContext context, CancellationToken _) =>
        {
            var connection = Connection(context);
            return await Query(connection, """
                SELECT a.id,a.penalty_id,a.body,a.created,a.status,a.decision,a.source,a.outcome,a.handled_at,cardinality(a.screenshots) AS image_count,
                   coalesce(a.created_by=@p0,false) OR coalesce(coalesce(g.reviewer,g.submitter)=@p0,false) AS conflicted,
                   p.player,p.kind,p.server_id,p.proposal_id,p.original,p.revoked,p.expires,n.nickname,
                   intake.name AS intake_name, handler.name AS handler_name
                FROM station_appeal a JOIN station_penalty p ON p.id=a.penalty_id
                LEFT JOIN station_proposal g ON g.id=p.proposal_id
                LEFT JOIN station_account intake ON intake.id=a.created_by
                LEFT JOIN station_account handler ON handler.id=a.handled_by
                LEFT JOIN station_player_name n ON n.player=p.player AND n.server_id=p.server_id
                WHERE (p.proposal_id IS NOT NULL AND EXISTS(SELECT 1 FROM station_reviewer r WHERE r.account_id=@p0))
                   OR (p.proposal_id IS NULL AND EXISTS(SELECT 1 FROM station_access s WHERE s.account_id=@p0 AND s.server_id=p.server_id))
                ORDER BY (a.status='pending') DESC,CASE WHEN a.status='pending' THEN a.created END ASC,
                         a.handled_at DESC, a.created DESC, a.id LIMIT 100
                """, Actor(context));
        });

        app.MapPost("/api/appeals",async Task<IResult> (HttpContext h)=>{
            var c=Connection(h);
            var actor=Actor(h);
            if(!await GlobalBans.Reviewer(c,actor))throw new Problem(403,"需要站点审核权限");
            var body=await GlobalBans.ReadAppeal(h);
            var (images,hashes)=GlobalBans.AppealFiles(body);
            var penalty=Input.Id(body,"penaltyId");
            var request=Input.Id(body,"requestId");
            var source=Input.Text(body,"source",80).Trim();
            var description=Input.Text(body,"body",2000).Trim();
            await using var tx=await c.BeginTransactionAsync();
            await Query(c,"SELECT pg_advisory_xact_lock(hashtextextended(@p0,0))","appeal:"+actor+":"+request);
            var record=(await Query(c,"""
                SELECT id,server_id,player
                FROM station_penalty WHERE (id=@p0 OR proposal_id=@p0) AND proposal_id IS NOT NULL AND removed_at IS NULL FOR UPDATE
                """,penalty)).SingleOrDefault()??throw new Problem(404,"找不到该全局封禁记录");
            penalty=(Guid)record["id"]!;
            var existing=(await Query(c,"""
                SELECT id,penalty_id,source,body,screenshot_hashes=@p2 as same_images FROM station_appeal WHERE created_by=@p0 AND request_id=@p1
                """,actor,request,hashes)).SingleOrDefault();
            if(existing!=null){
                if(existing["same_images"] is not true||!Equals(existing["penalty_id"],penalty)||!Equals(existing["source"],source)||!Equals(existing["body"],description))
                    throw new Problem(409,"请求编号已用于另一份工单");
                return Results.Ok(new{id=existing["id"]});
            }
            if((await Query(c,"SELECT 1 FROM station_appeal WHERE penalty_id=@p0 AND status='pending' LIMIT 1",penalty)).Count>0)
                throw new Problem(409,"该封禁已有待处理工单");
            var id=Guid.NewGuid();
            await Query(c,"""
                INSERT INTO station_appeal(id,request_id,penalty_id,body,created_by,source,screenshots,screenshot_hashes) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)
                """,id,request,penalty,description,actor,source,images,hashes);
            await Audit(c,(Guid)record["server_id"]!,actor.ToString(),"reviewer","appeal.intake",(string)record["player"]!,"",null,
                new{id,penalty,source,hashes},h.Connection.RemoteIpAddress?.ToString());
            await tx.CommitAsync();
            return Results.Ok(new{id});
        });

        app.MapPost("/api/appeals/decision", async (HttpContext context, JsonElement body) =>
        {
            var connection = Connection(context);
            var id = Input.Id(body, "appealId");
            var reason = Input.Text(body, "reason", 2000);
            var actor = Actor(context);
            await using var transaction = await connection.BeginTransactionAsync();
            var record = (await Query(connection, """
                SELECT a.status,a.created_by,p.server_id,p.proposal_id,p.id AS penalty_id,p.player,p.revoked,
                (SELECT coalesce(reviewer,submitter) FROM station_proposal WHERE id=p.proposal_id) AS original_reviewer,
                CASE WHEN p.proposal_id IS NOT NULL AND EXISTS(SELECT 1 FROM station_reviewer WHERE account_id=@p1) THEN 'reviewer'
                  WHEN p.proposal_id IS NULL THEN (SELECT s.role FROM station_access s WHERE s.account_id=@p1 AND s.server_id=p.server_id) END AS actor_role
                FROM station_appeal a JOIN station_penalty p ON p.id=a.penalty_id WHERE a.id=@p0 FOR UPDATE OF a,p
                """, id, actor)).SingleOrDefault();
            if (record?["actor_role"] is not string role) throw new Problem(404, "申诉不存在或超出权限范围");
            if (!Equals(record["status"], "pending")) throw new Problem(409, "工单已经处理");
            if(Equals(record["created_by"],actor)||Equals(record["original_reviewer"],actor))
                throw new Problem(403,"代录人与原案审核人不能复核本案");
            var outcome=body.TryGetProperty("outcome",out _)?Input.Text(body,"outcome",16):"uphold";
            if(outcome is not ("uphold" or "revoke"))throw new Problem(400,"请选择处理结果");
            var server=(Guid)record["server_id"]!;
            var player=(string)record["player"]!;
            var ip=context.Connection.RemoteIpAddress?.ToString();
            if(outcome=="revoke"){
                if(role!="reviewer"||record["proposal_id"]==null)throw new Problem(403,"只能改判全站封禁");
                if(record["revoked"]!=null)throw new Problem(409,"该全局处罚已解除，请刷新");
                var changed=(await Query(connection,"UPDATE station_penalty SET revoked=now() WHERE id=@p0 RETURNING revoked",record["penalty_id"])).Single();
                await Audit(connection,server,actor.ToString(),role,"global.revoke",player,reason,record,
                    new{appeal=id,proposal_id=record["proposal_id"],penalty=record["penalty_id"],revoked=changed["revoked"]},ip);
            }
            await Query(connection, "UPDATE station_appeal SET status='closed',decision=@p0,handled_by=@p1,handled_at=now(),outcome=@p3 WHERE id=@p2", reason, actor, id,outcome);
            await Audit(connection,server,actor.ToString(),role,"appeal.close",player,reason,new{status="pending"},new{appeal=id,status="closed",outcome,penalty=record["penalty_id"]},ip);
            await transaction.CommitAsync();
            return Results.Ok(new { id });
        });
    }

    static Guid Actor(HttpContext context) => (Guid)context.Items["account"]!;
    static NpgsqlConnection Connection(HttpContext context) => (NpgsqlConnection)context.Items["connection"]!;
}
