// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using System.Text.Json;
using static Store;

static class WarningRules
{
    public static async Task<object> Configure(NpgsqlConnection c,Guid server,string actor,string role,JsonElement b,string? ip)
    {
        var mode=Input.Text(b,"action");var why=Input.AuditNote(b);
        var family=mode=="create"?Guid.NewGuid():Input.Id(b,"ruleId");
        if(mode is not("create" or "edit" or "delete"))throw new Problem(400,"未知规则操作");
        var prior=(await Query(c,"SELECT * FROM station_rule WHERE server_id=@p0 AND family=@p1 AND NOT deleted",server,family)).SingleOrDefault();
        if(mode!="create" && prior==null)throw new Problem(404,"规则不存在");
        if(prior!=null && Number(b,"version",1,int.MaxValue)!=(int)prior["version"]!)throw new Problem(409,"请重新加载规则版本");
        string action=mode=="delete"?(string)prior!["action"]!:Input.Text(b,"disposition");
        if(action is not("popup" or "broadcast" or "mute" or "kick" or "ban"))throw new Problem(400,"未知处置方式");
        int threshold=mode=="delete"?(int)prior!["threshold"]!:Number(b,"threshold",1,10000);
        int seconds=mode=="delete"?(int)prior!["seconds"]!:action is "ban" or "mute"?Number(b,"seconds",1,31536000):0;
        var targets=await Query(c,"SELECT b.id FROM station_server a JOIN station_server b ON b.id=a.id OR (a.sync_enabled AND b.sync_enabled AND b.sync_group=a.sync_group) WHERE a.id=@p0 AND station_operable(b.id) UNION SELECT dest FROM station_branch_peers WHERE source=@p0 AND station_operable(dest) AND 'rules'=ANY(features)",server);
        var changedAt=DateTime.UtcNow;
        foreach(var row in targets){
            var dest=(Guid)row["id"]!;
            var old=(await Query(c,"SELECT * FROM station_rule WHERE server_id=@p0 AND family=@p1",dest,family)).SingleOrDefault();
            var next=(await Query(c,"""
                INSERT INTO station_rule(server_id,family,version,threshold,action,seconds,enabled,deleted,changed_at) VALUES(@p0,@p1,1,@p2,@p3,@p4,true,@p5,@p6)
                ON CONFLICT(server_id,family) DO UPDATE SET version=station_rule.version+1, threshold=excluded.threshold,
                  action=excluded.action,seconds=excluded.seconds,deleted=excluded.deleted,changed_at=excluded.changed_at RETURNING *
                """,dest,family,threshold,action,seconds,mode=="delete",changedAt)).Single();
            await Audit(c,dest,actor,role,dest==server?"rule."+mode:"rule.sync",family.ToString(),why,old,new{source=server,next},ip);
        }
        return new{ruleId=family};
    }
    static int Number(JsonElement b,string key,int min,int max){
        if(!b.TryGetProperty(key,out var v)||v.ValueKind!=JsonValueKind.Number||!v.TryGetInt32(out var n)||n<min||n>max)throw new Problem(400,"数值无效 "+key);
        return n;
    }
    public static async Task Evaluate(NpgsqlConnection c,Guid warning,string player)
    {
        var hits=await Query(c,"""
            WITH counts AS (
                SELECT d.server_id,count(*)::integer AS total FROM station_warning_delivery d
                JOIN station_penalty p ON p.id=d.warning_id
                WHERE p.player=@p1 AND d.counted AND p.revoked IS NULL AND (p.expires IS NULL OR p.expires>now())
                AND d.server_id IN (SELECT server_id FROM station_warning_delivery WHERE warning_id=@p0)
                GROUP BY d.server_id)
            SELECT r.*,n.total,s.game_kind,s.translate FROM station_rule r JOIN counts n USING(server_id) JOIN station_server s ON s.id=r.server_id
            WHERE r.enabled AND NOT r.deleted AND s.auto_actions AND n.total>=r.threshold
            """,warning,player);
        var source=(await Query(c,"SELECT actor,original FROM station_penalty WHERE id=@p0",warning)).Single();
        foreach(var rule in hits){
            var dest=(Guid)rule["server_id"]!;var disposition=Guid.NewGuid();
            var applied=await Query(c,"""
                INSERT INTO station_disposition(id,server_id,warning_id,family,rule_version,count_at_trigger,action,seconds)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7) ON CONFLICT DO NOTHING RETURNING id
                """,disposition,dest,warning,rule["family"],rule["version"],rule["total"],rule["action"],rule["seconds"]);
            if(applied.Count==0)continue;
            await Audit(c,dest,"warning-engine","system","rule.trigger",player,"有效警告达到阈值",null,new{warning,disposition,rule},null);
            string action=(string)rule["action"]!;
            var actor=(Guid)source["actor"]!;
            var original=(string)source["original"]!;
            string state;
            if(action=="ban"){
                var penalty=Guid.NewGuid();
                await Query(c,"""
                    INSERT INTO station_penalty(id,server_id,actor,request_id,player,kind,original,expires,translation_status)
                    VALUES(@p0,@p1,@p2,@p3,@p4,'ban',@p5,now()+@p6::integer*interval '1 second',@p7)
                    """,penalty,dest,actor,disposition,player,original,rule["seconds"],(bool)rule["translate"]!?"pending":"off");
                await Query(c,"UPDATE station_disposition SET penalty_id=@p0 WHERE id=@p1",penalty,disposition);
                await Audit(c,dest,"warning-engine","system","ban.auto",player,original,null,new{penalty,warning,disposition},null);
                state="registered";
            }else if(Equals(rule["game_kind"],"classified") && action!="mute"){
                string kind=action=="popup"?"warning":action;
                state=await LiveManagement.QueueWarning(c,dest,actor,"system",warning,player,original,null,kind,disposition)
                    ?"queued":"player_unavailable";
            }else state="unsupported";
            await Query(c,"UPDATE station_disposition SET state=@p0 WHERE id=@p1",state,disposition);
        }
    }
    public static async Task SyncSnapshot(NpgsqlConnection c, Guid server, Guid group, string actor, string role, string? ip,bool branch=false)
    {
        var peers=await Query(c,branch?"SELECT server_id AS id FROM station_branch_active WHERE id=@p0 AND station_operable(server_id)":"SELECT id FROM station_server WHERE sync_group=@p0 AND sync_enabled AND station_operable(id)",group);
        var snapshot=await Query(c,"""
            SELECT DISTINCT ON(r.family) r.* FROM station_rule r JOIN station_server s ON s.id=r.server_id
            WHERE station_operable(s.id) AND CASE WHEN @p1 THEN EXISTS(SELECT FROM station_branch_active b WHERE b.id=@p0 AND b.server_id=s.id)
                 ELSE s.sync_group=@p0 AND s.sync_enabled END ORDER BY r.family,r.changed_at DESC,r.server_id
            """,group,branch);
        foreach(var rule in snapshot)
        foreach(var peer in peers)
        {
            var dest=(Guid)peer["id"]!;
            var written=await Query(c,"""
                INSERT INTO station_rule(server_id,family,version,threshold,action,seconds,enabled,deleted,changed_at)
                VALUES(@p0,@p1,1,@p2,@p3,@p4,@p5,@p6,@p7)
                ON CONFLICT(server_id,family) DO UPDATE SET version=station_rule.version+1,threshold=excluded.threshold,
                  action=excluded.action,seconds=excluded.seconds,enabled=excluded.enabled,deleted=excluded.deleted,changed_at=excluded.changed_at
                WHERE station_rule.changed_at<excluded.changed_at RETURNING *
                """,dest,rule["family"],rule["threshold"],rule["action"],rule["seconds"],rule["enabled"],rule["deleted"],rule["changed_at"]);
            if(written.Count>0)await Audit(c,dest,actor,role,"rule.sync",rule["family"]?.ToString(),"合作组规则版本同步",null,new{source=rule["server_id"],joined=server,rule=written[0]},ip);
        }
    }
}

