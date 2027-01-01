// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using System.Text;
using Npgsql;
using static Store;

// A native list entry proves a ban, not who pressed the button. Never attribute it
// to the workspace owner. The game has already enforced it on the source server.
static class NativeBanSync
{
    public const string ActorMarker="system:classified-native-ban";
    internal sealed record Report(string Scope, DateTime Expires, string Reason, long FileTime, string? ReasonHash)
    {
        public string Description => $"{Reason} · 到期 {Expires:yyyy-MM-dd HH:mm:ss} UTC";
    }

    public static Report? Parse(string state,long at)
    {
        var p=state.Split(':');
        if(p.Length is not (3 or 4) || p[0].Length is <1 or >52 || p[2].Length>1200 ||
           (p.Length==4 && (p[3].Length!=64 || !p[3].All(Uri.IsHexDigit))) ||
           !long.TryParse(p[1],NumberStyles.None,CultureInfo.InvariantCulture,out var fileTime) ||
           fileTime is <125911584000000000L or >2650467743999999999L)return null;
        if(p[0]!="-"){
            var scope=p[0].Split('.');
            if(scope.Length!=2 || !Guid.TryParseExact(scope[0],"N",out _) ||
               !long.TryParse(scope[1],NumberStyles.None,CultureInfo.InvariantCulture,out var revision) || revision<1)return null;
        }
        var expires=DateTime.FromFileTimeUtc(fileTime-fileTime%10);
        if(new DateTimeOffset(expires).ToUnixTimeSeconds()<=at)return null;
        try{
            var reason=new UTF8Encoding(false,true).GetString(Convert.FromBase64String(p[2]));
            if(reason.Length>300 || reason.Any(char.IsControl))return null;
            return new(p[0],expires,string.IsNullOrWhiteSpace(reason)?"游戏内封禁（未填写理由）":reason,
                fileTime,p.Length==4?p[3].ToUpperInvariant():null);
        }catch(FormatException){return null;}catch(DecoderFallbackException){return null;}
    }

    const string Active="""
        FROM station_branch_active a JOIN station_branch b ON b.id=a.id
        JOIN station_workspace w ON w.id=b.workspace_id
        JOIN station_workspace_login l ON l.id=w.owner_id AND l.owner_enabled
        JOIN station_account o ON o.id=w.owner_id AND o.disabled_at IS NULL
        WHERE a.server_id=@p0 AND a.features @> ARRAY['bans','native_bans']
        """;

    public static async Task<string> Scope(NpgsqlConnection c,Guid source)
    {
        var row=(await Query(c,"SELECT b.id,b.revision "+Active,source)).SingleOrDefault();
        return row==null?"-":$"{row["id"]:N}.{row["revision"]}";
    }

    // Derive the outbox from the committed revocation on the original penalty.
    // A peer-only revocation, a regular center ban or a workspace transfer cannot
    // schedule a native edit. One edit per policy keeps disk work off busy frames.
    public static async Task AppendRelease(NpgsqlConnection c,Guid server,StringBuilder payload)
    {
        var job=(await Query(c,"""
            WITH candidate AS (
            SELECT o.penalty_id,split_part(p.player,'@',1) AS uid,l.boot
            FROM station_native_ban_origin o
            JOIN station_penalty p ON p.id=o.penalty_id AND p.server_id=o.server_id AND p.id=p.branch_batch
            JOIN station_branch_active b ON b.server_id=o.server_id AND b.id=p.branch_id AND b.features @> ARRAY['bans','native_bans']
            JOIN station_workspace_server ws ON ws.server_id=o.server_id AND ws.workspace_id=o.workspace_id
            JOIN station_live l ON l.server_id=o.server_id AND l.seen>now()-interval '30 seconds'
            WHERE o.server_id=@p0 AND o.outcome IS NULL AND p.revoked IS NOT NULL AND p.expires>now()
              AND station_operable(o.server_id)
              AND (o.sent_at IS NULL OR o.sent_boot IS DISTINCT FROM l.boot OR
                   o.sent_at<=now()-make_interval(secs=>least(60,2<<least(5,o.deliveries))))
            ORDER BY o.sent_at NULLS FIRST,p.revoked,p.id LIMIT 1 FOR UPDATE OF o SKIP LOCKED
            )
            UPDATE station_native_ban_origin o SET
                attempt_id=CASE WHEN o.sent_boot IS NOT NULL AND o.sent_boot<>c.boot THEN gen_random_uuid()
                                ELSE coalesce(o.attempt_id,o.penalty_id) END,
                sent_boot=c.boot,sent_at=now(),deliveries=least(o.deliveries+1,1000000)
            FROM candidate c WHERE o.penalty_id=c.penalty_id
            RETURNING o.attempt_id AS penalty_id,o.file_time,o.reason_hash,c.uid,c.boot
            """,server)).SingleOrDefault();
        if(job==null)return;
        payload.Append("Q\tstation-native-release-v1\t").Append(job["penalty_id"]).Append('\t')
            .Append(job["boot"]).Append(':').Append(job["uid"]).Append(':')
            .Append(((long)job["file_time"]!).ToString(CultureInfo.InvariantCulture)).Append(':')
            .Append(job["reason_hash"]).Append('\n');
    }

    public static async Task ConfirmRelease(NpgsqlConnection c,Guid server,Guid boot,Guid attempt,string outcome)
    {
        var result=await Query(c,"""
            UPDATE station_native_ban_origin o SET outcome=@p2,confirmed_at=now()
            FROM station_penalty p,station_workspace_server ws
            WHERE o.server_id=@p0 AND o.attempt_id=@p1 AND o.sent_boot=@p3 AND o.outcome IS NULL
              AND ws.server_id=o.server_id AND ws.workspace_id=o.workspace_id
              AND p.id=o.penalty_id AND p.server_id=o.server_id AND p.revoked IS NOT NULL
            RETURNING p.player,o.penalty_id
            """,server,attempt,outcome,boot);
        if(result.Count==1)await Audit(c,server,"node:"+server,"node","native.ban.release",
            (string)result[0]["player"]!,"游戏原生黑名单解封回执",null,new{penalty=result[0]["penalty_id"],attempt,outcome},null);
    }

    // Called only for newly inserted events, in the same transaction as the receipt.
    public static async Task<string> Apply(NpgsqlConnection c,Guid source,string player,long at,Report report)
    {
        if(report.Scope=="-")return "仅记录，未开启游戏内封禁同步";
        if(report.Expires<=DateTime.UtcNow)return "已到期，未同步";
        var group=(await Query(c,"SELECT b.id,b.revision,b.workspace_id "+Active+" FOR SHARE OF b",source)).SingleOrDefault();
        if(group==null || report.Scope!=$"{group["id"]:N}.{group["revision"]}")return "分服设置已变化，未同步";
        var branch=(Guid)group["id"]!;
        var members=await Query(c,"""
            SELECT s.id,s.translate,station_operable(s.id) AS available,
              EXISTS(SELECT FROM station_game_identity i WHERE i.server_id=s.id AND i.uid=@p1
                AND (i.panel_access OR i.bound_account IS NOT NULL)) OR
              EXISTS(SELECT FROM station_branch_native n WHERE n.server_id=s.id AND n.uid=@p1 AND n.panel_access) OR
              EXISTS(SELECT FROM station_live l CROSS JOIN LATERAL jsonb_array_elements(l.roster) p
                WHERE l.server_id=s.id AND l.seen>now()-interval '20 seconds'
                AND p->>'Identity'=@p2 AND p->>'Protected'='true') AS protected
            FROM station_branch_active a JOIN station_server s ON s.id=a.server_id
            WHERE a.id=@p0 AND s.game_kind='classified' ORDER BY s.id
            """,branch,long.Parse(player.Split('@')[0],CultureInfo.InvariantCulture),player);
        if(members.Count<2 || !members.Any(m=>Equals(m["id"],source)) || members.Any(m=>m["available"] is not true))
            return "分服不可用，未同步";
        if(members.Any(m=>m["protected"] is true))return "目标受保护，未同步";
        // A disabled, non-login actor also keeps native actions distinct in existing ban views.
        await Query(c,"""
            INSERT INTO station_account(id,name,token_hash,disabled_at)
            VALUES(gen_random_uuid(),'游戏原生黑名单',@p0,now()) ON CONFLICT(token_hash) DO NOTHING
            """,ActorMarker);
        var actor=(Guid)(await Query(c,"SELECT id FROM station_account WHERE token_hash=@p0 AND disabled_at IS NOT NULL",ActorMarker)).Single()["id"]!;
        var request=Guid.ParseExact(Digest($"{source:N}/{player}/{report.Expires.Ticks}")[..32],"N");
        var batch=Guid.NewGuid();
        foreach(var member in members.OrderByDescending(m=>Equals(m["id"],source))){
            var dest=(Guid)member["id"]!;
            var id=dest==source?batch:Guid.NewGuid();
            var created=await Query(c,"""
                INSERT INTO station_penalty(id,server_id,actor,request_id,player,kind,original,at,expires,translation_status,branch_batch,branch_id)
                VALUES(@p0,@p1,@p2,@p3,@p4,'ban',@p5,to_timestamp(@p6),@p7,@p8,@p9,@p10)
                ON CONFLICT(server_id,actor,request_id) DO NOTHING RETURNING id
                """,id,dest,actor,request,player,report.Reason,at,report.Expires,member["translate"] is true?"pending":"off",batch,branch);
            if(created.Count==0){
                if(dest==source)return "已处理，未重复封禁";
                throw new InvalidOperationException("Native ban batch conflict");
            }
            await Audit(c,dest,actor.ToString(),"node","ban.create",player,report.Reason,null,
                new{penalty=id,branch,source,native=true,batch,expires=report.Expires},null);
        }
        if(report.ReasonHash!=null)
            await Query(c,"""
                INSERT INTO station_native_ban_origin(penalty_id,server_id,workspace_id,file_time,reason_hash)
                VALUES(@p0,@p1,@p2,@p3,@p4)
                """,batch,source,group["workspace_id"],report.FileTime,report.ReasonHash);
        return $"分服组已登记 {members.Count} 服";
    }
}
