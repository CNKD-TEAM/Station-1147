// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using System.Text.Json;
using static Store;

static class Cooperation
{
    // Pausing is reversible. Leaving with the last owned server ends the grant.
    public static Task RemoveEmptyGrants(NpgsqlConnection c,Guid workspace)=>Query(c,"""
        DELETE FROM station_workspace_group_sync g WHERE g.workspace_id=@p0 AND NOT EXISTS(
            SELECT 1 FROM station_workspace_server w JOIN station_server s ON s.id=w.server_id
            WHERE w.workspace_id=g.workspace_id AND s.sync_group=g.sync_group AND s.retired_at IS NULL)
        """,workspace);
    public static async Task CopyTemplate(NpgsqlConnection c,Guid source,Dictionary<string,object?> t,string actor,string role,string? ip)
    {
        var peers=await Query(c,"""
            SELECT b.id FROM station_server a JOIN station_server b ON b.sync_group=a.sync_group
            WHERE a.id=@p0 AND station_operable(b.id) AND a.sync_enabled AND b.sync_enabled AND b.id<>a.id
            UNION SELECT dest FROM station_branch_peers WHERE source=@p0 AND station_operable(dest) AND 'templates'=ANY(features)
            """,source);
        foreach(var p in peers)await Copy(c,source,(Guid)p["id"]!,t,actor,role,ip);
    }
    static async Task Copy(NpgsqlConnection c,Guid source,Guid dest,Dictionary<string,object?> t,string actor,string role,string? ip)
    {
        var family=t["family"]??t["id"];
        var prior=(await Query(c,"SELECT * FROM station_template WHERE server_id=@p0 AND family=@p1",dest,family)).SingleOrDefault();
        if(prior==null && (bool)t["deleted"]!)return;
        var next=(await Query(c,"""
            INSERT INTO station_template(id,server_id,version,body,tag,kind,deleted,family,changed_at,min_seconds,max_seconds)
            VALUES(@p0,@p1,1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
            ON CONFLICT(server_id,family) DO UPDATE SET version=station_template.version+1,
              min_seconds=excluded.min_seconds,max_seconds=excluded.max_seconds,
              body=excluded.body,tag=excluded.tag,kind=excluded.kind,deleted=excluded.deleted,changed_at=excluded.changed_at
            RETURNING *
            """,Guid.NewGuid(),dest,t["body"],t["tag"],t["kind"],t["deleted"],family,t["changed_at"],t["min_seconds"],t["max_seconds"])).Single();
        await Audit(c,dest,actor,role,"template.sync",family!.ToString(),"合作服模板变更",prior,new{source,next},ip);
    }
    public static async Task<object> Change(NpgsqlConnection c,Guid server,string actor,string role,JsonElement b,string? ip)
    {
        if(role!="owner")throw new Problem(403,"仅服主可管理合作关系");
        var action=Input.Text(b,"action");var reason=Input.AuditNote(b);
        var state=(await Query(c,"SELECT sync_group,sync_enabled FROM station_server WHERE id=@p0",server)).Single();
        var group=(Guid?)state["sync_group"];
        var target=server;
        object result;
        if(action=="invite"){
            target=Input.Id(b,"destination");
            if(target==server||(await Query(c,"SELECT id FROM station_server WHERE id=@p0 AND station_operable(id) AND game_kind=(SELECT game_kind FROM station_server WHERE id=@p1)",target,server)).Count==0)throw new Problem(400,"目标服无效");
            group??=Guid.NewGuid();
            if(state["sync_group"]==null)await Query(c,"UPDATE station_server SET sync_group=@p0,sync_enabled=true WHERE id=@p1",group,server);
            await Query(c,"""
                UPDATE station_invite SET status='cancelled' WHERE source=@p0 AND destination=@p1 AND status='pending'
                    AND created_at<=now()-interval '7 days'
                """,server,target);
            var invite=Guid.NewGuid();
            if((await Query(c,"INSERT INTO station_invite(id,group_id,source,destination) VALUES(@p0,@p1,@p2,@p3) ON CONFLICT DO NOTHING RETURNING id",invite,group,server,target)).Count==0)throw new Problem(409,"已有待处理邀请");
            result=new{invite,group,destination=target};
        }else if(action is "accept" or "reject"){
            var inv=Input.Id(b,"invite");
            var row=(await Query(c,"SELECT * FROM station_invite WHERE id=@p0 AND destination=@p1 AND status='pending' AND created_at>now()-interval '7 days'",inv,server)).SingleOrDefault()??throw new Problem(404,"邀请不存在或已经过期");
            if(action=="accept"){
                if(group!=null)throw new Problem(409,"请先退出现有合作组");
                if((await Query(c,"SELECT id FROM station_server WHERE id=@p0 AND station_operable(id) AND sync_group=@p1 AND sync_enabled",row["source"],row["group_id"])).Count==0)throw new Problem(409,"邀请来源已离开或关闭同步");
                await Query(c,"UPDATE station_server SET sync_group=@p0,sync_enabled=true WHERE id=@p1",row["group_id"],server);
                await SyncTemplates(c,(Guid)row["group_id"]!,actor,role,ip);
                await WarningRules.SyncSnapshot(c,server,(Guid)row["group_id"]!,actor,role,ip);
            }
            await Query(c,"UPDATE station_invite SET status=@p0 WHERE id=@p1",action,inv);result=new{invite=inv,action};
        }else if(action=="reconcile"){
            if(group==null||state["sync_enabled"] is not true)throw new Problem(409,"合作同步尚未开启");
            await SyncTemplates(c,group.Value,actor,role,ip);
            await WarningRules.SyncSnapshot(c,server,group.Value,actor,role,ip);
            result=new{action,group};
        }else if(action is "leave" or "disable" or "enable"){
            if(group==null)throw new Problem(409,"当前没有合作组");
            if(action=="leave"){
                await Query(c,"UPDATE station_server SET sync_group=NULL,sync_enabled=false WHERE id=@p0",server);
                var owner=await Query(c,"SELECT workspace_id FROM station_workspace_server WHERE server_id=@p0",server);
                if(owner.SingleOrDefault()?["workspace_id"] is Guid workspace)await RemoveEmptyGrants(c,workspace);
            }
            else await Query(c,"UPDATE station_server SET sync_enabled=@p0 WHERE id=@p1",action=="enable",server);
            if(action=="enable"){
                await SyncTemplates(c,group.Value,actor,role,ip);
                await WarningRules.SyncSnapshot(c,server,group.Value,actor,role,ip);
            }
            if(action!="enable"){
                await Query(c,"UPDATE station_invite SET status='cancelled' WHERE source=@p0 AND status='pending'",server);
                await Query(c,"UPDATE station_warning_delivery d SET counted=false FROM station_penalty p WHERE d.warning_id=p.id AND d.server_id=@p0 AND p.server_id<>@p0",server);
            }
            result=new{action};
        }else throw new Problem(400,"未知分组操作");
        await Audit(c,server,actor,role,"sync."+action,target.ToString(),reason,state,result,ip);return result;
    }
    public static async Task SyncTemplates(NpgsqlConnection c,Guid group,string actor,string role,string? ip,bool branch=false)
    {
        var copies=await Query(c,"""
            SELECT t.* FROM station_template t JOIN station_server s ON s.id=t.server_id
            WHERE station_operable(s.id) AND CASE WHEN @p1 THEN EXISTS(SELECT FROM station_branch_active b WHERE b.id=@p0 AND b.server_id=s.id)
                 ELSE s.sync_group=@p0 AND s.sync_enabled END ORDER BY t.family,t.changed_at DESC,t.version DESC,t.id
            """,group,branch);
        var peers=await Query(c,branch?"SELECT server_id AS id FROM station_branch_active WHERE id=@p0 AND station_operable(server_id)":
            "SELECT id FROM station_server WHERE sync_group=@p0 AND sync_enabled AND station_operable(id)",group);
        foreach(var family in copies.GroupBy(t=>(Guid)t["family"]!))
        {
            var newest=family.First();
            var source=(Guid)newest["server_id"]!;
            foreach(var peer in peers)
            {
                var dest=(Guid)peer["id"]!;
                var current=family.FirstOrDefault(t=>Equals(t["server_id"],dest));
                if(dest!=source&&(current==null||(DateTime)current["changed_at"]!<(DateTime)newest["changed_at"]!))
                    await Copy(c,source,dest,newest,actor,role,ip);
            }
        }
    }
}


