// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using static Store;

static partial class WorkspaceAdmin
{
    // Keep immutable references from evidence, tickets and the audit trail. The ordinary
    // history views omit corrected records. Enforcement also checks revoked on the base table.
    static async Task<IResult> RemovePenalty(HttpContext h, JsonElement body)
    {
        var actor=Account(h);
        if(!actor.Platform)throw new Problem(403,"仅中心管理员可以删除误判记录");
        var id=Input.Id(body,"penaltyId");
        var player=Input.Text(body,"player",128);
        var reason=Input.Text(body,"reason",500).Trim();
        if(reason.Length==0)throw new Problem(400,"请填写误判原因");
        var c=Connection(h);
        await using var tx=await c.BeginTransactionAsync();
        var rows=await Query(c,"""
            SELECT p.id,p.player,p.kind,p.server_id,p.proposal_id,p.branch_batch,p.revoked,p.at
            FROM station_penalty src JOIN station_penalty p
              ON p.id=src.id OR (src.branch_batch IS NOT NULL AND p.branch_batch=src.branch_batch)
            WHERE src.id=@p0 AND src.player=@p1 AND src.removed_at IS NULL
              AND p.player=src.player AND p.kind=src.kind AND p.removed_at IS NULL
            ORDER BY p.id FOR UPDATE OF p
            """,id,player);
        if(rows.Count==0)throw new Problem(409,"该记录已删除或玩家不匹配，请刷新");
        foreach(var row in rows){
            var key=(Guid)row["id"]!;
            await Query(c,"UPDATE station_penalty SET removed_at=now(),revoked=coalesce(revoked,now()) WHERE id=@p0",key);
            if(Equals(row["kind"],"warning"))
                await Query(c,"UPDATE station_warning_delivery SET counted=false WHERE warning_id=@p0 AND counted",key);
            await Query(c,"""
                UPDATE station_appeal SET status='closed',outcome='revoke',handled_at=now(),
                    handled_by=@p1,decision='中心已纠正误判，相关记录已删除。'
                WHERE penalty_id=@p0 AND status='pending'
                """,key,actor.Id);
            await Audit(c,(Guid)row["server_id"]!,actor.Id.ToString(),actor.Role,"penalty.remove",player,reason,
                row,new{penalty=key,removed=true},h.Connection.RemoteIpAddress?.ToString());
        }
        await tx.CommitAsync();
        return Results.Ok(new{removed=rows.Count});
    }

    static async Task<IResult> MyBanAppeals(HttpContext h)
    {
        var actor=Account(h);
        if(actor.Role is not ("owner" or "member"))throw new Problem(403,"需要服主或已授权的管理成员");
        return Results.Ok(await Query(Connection(h),"""
            SELECT a.id,a.created,a.status,a.body,a.decision,p.player,cardinality(a.screenshots) AS image_count
            FROM station_appeal a JOIN station_penalty p ON p.id=a.penalty_id
            WHERE a.created_by=@p0 AND (
                (@p1='owner' AND a.source='服主代申诉') OR
                (@p1='member' AND a.source='管理成员代申诉' AND EXISTS(
                    SELECT FROM station_authorized_account aa JOIN station_workspace_server ws USING(server_id)
                    WHERE aa.account=@p0 AND ws.workspace_id=@p2 AND aa.server_id=a.intake_server
                      AND 'appeal.submit'=ANY(aa.permissions) AND station_operable(aa.server_id))))
            ORDER BY a.created DESC LIMIT 50
            """,actor.Id,actor.Role,actor.Scope));
    }

    static async Task<IResult> AppealImage(HttpContext h,Guid id,int index)
    {
        var user=Account(h);
        if(index is <0 or >=10)throw new Problem(404,"未找到截图");
        var row=(await Query(Connection(h),"""
            SELECT a.screenshots[@p4] AS image
            FROM station_appeal a JOIN station_penalty p ON p.id=a.penalty_id
            WHERE a.id=@p3 AND cardinality(a.screenshots)>=@p4 AND (
              (@p5 AND p.proposal_id IS NOT NULL) OR
              (a.created_by=@p0 AND ((@p1='owner' AND a.source='服主代申诉') OR
                (@p1='member' AND a.source='管理成员代申诉' AND EXISTS(
                  SELECT FROM station_authorized_account aa JOIN station_workspace_server ws USING(server_id)
                  WHERE aa.account=@p0 AND ws.workspace_id=@p2 AND aa.server_id=a.intake_server
                    AND 'appeal.submit'=ANY(aa.permissions) AND station_operable(aa.server_id))))))
            """,user.Id,user.Role,user.Scope,id,index+1,user.Reviewer)).SingleOrDefault();
        if(row?["image"] is not byte[] bytes)throw new Problem(404,"截图不存在或无权查看");
        h.Response.Headers.CacheControl="private, no-store";
        return Results.Ok(new{image=bytes,mime=bytes[0]==137?"image/png":"image/jpeg"});
    }

    static async Task<IResult> SubmitBanAppeal(HttpContext h,JsonElement body)
    {
        var actor=Account(h);
        if(actor.Role is not ("owner" or "member"))throw new Problem(403,"需要服主或已授权的管理成员");
        var c=Connection(h);
        var request=Input.Id(body,"requestId");
        var (images,hashes)=GlobalBans.AppealFiles(body);
        var id=Input.Id(body,"penaltyId");
        var server=Input.Id(body,"server");
        var text=Input.Text(body,"body",2000).Trim();
        if(text.Length==0)throw new Problem(400,"请填写申诉理由");
        await using var tx=await c.BeginTransactionAsync();
        var penalty=(await Query(c,"""
            SELECT p.player FROM station_visible_penalty p
            JOIN station_server src ON src.id=p.server_id
            JOIN station_server dest ON dest.game_kind=src.game_kind
            JOIN station_workspace_server ws ON ws.server_id=dest.id
            JOIN station_workspace w ON w.id=ws.workspace_id
            WHERE p.id=@p0 AND p.kind='ban' AND p.proposal_id IS NOT NULL AND p.revoked IS NULL
              AND (p.expires IS NULL OR p.expires>now()) AND dest.id=@p1
              AND ((@p3='owner' AND w.owner_id=@p2) OR (@p3='member' AND w.id=@p4 AND EXISTS(
                  SELECT FROM station_authorized_account aa WHERE aa.server_id=dest.id AND aa.account=@p2
                    AND 'appeal.submit'=ANY(aa.permissions))))
              AND dest.retired_at IS NULL AND station_operable(dest.id) FOR UPDATE OF p
            """,id,server,actor.Id,actor.Role,actor.Scope)).SingleOrDefault()??throw new Problem(404,"未找到对该服生效的全局封禁");
        var source=actor.Role=="owner"?"服主代申诉":"管理成员代申诉";
        var ticket=Guid.NewGuid();
        var result=await Query(c,"""
            INSERT INTO station_appeal(id,request_id,penalty_id,body,created_by,source,intake_server,screenshots,screenshot_hashes)
            SELECT @p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8
            WHERE NOT EXISTS(SELECT FROM station_appeal WHERE penalty_id=@p2 AND status='pending')
            ON CONFLICT DO NOTHING RETURNING id
            """,ticket,request,id,text,actor.Id,source,server,images,hashes);
        if(result.Count==0){
            var prior=await Query(c,"SELECT id FROM station_appeal WHERE request_id=@p0 AND created_by=@p1 AND penalty_id=@p2 AND body=@p3 AND source=@p4 AND intake_server=@p5 AND screenshot_hashes=@p6",request,actor.Id,id,text,source,server,hashes);
            if(prior.Count==1)return Results.Ok(prior[0]);
            throw new Problem(409,"已有待复核的申诉或请求已提交，请勿重复提交");
        }
        await Audit(c,server,actor.Id.ToString(),actor.Role,"appeal.submit",(string)penalty["player"]!,"",null,
            new{ticket,penalty=id,hashes},h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{id=ticket});
    }
}

