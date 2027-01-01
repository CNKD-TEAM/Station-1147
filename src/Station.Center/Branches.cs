// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

static partial class WorkspaceAdmin
{
    static readonly string[] BranchFeatures=["admins","titles","native","web","bans","native_bans","warnings","rules","templates","hours"];

    static async Task<IResult> BranchOverview(HttpContext h,CancellationToken _)
    {
        var c=Connection(h);
        var workspace=await Owned(c,Account(h));
        var servers=await Query(c,"""
            SELECT s.id,s.name,s.game_kind,m.branch_id,s.acknowledged_at,
                n.seen AS native_seen,
                (SELECT count(*) FROM station_branch_source v WHERE v.server_id=s.id AND NOT native) AS identities,
                (SELECT count(*) FROM station_branch_source v WHERE v.server_id=s.id AND native) AS native_count,
                (SELECT count(*) FROM station_branch_inherited i WHERE i.server_id=s.id) AS inherited,
                (SELECT count(*) FROM station_authorized_account a WHERE a.server_id=s.id) AS staff
            FROM station_server s JOIN station_workspace_server w ON s.id=w.server_id
            LEFT JOIN station_branch_member m ON m.server_id=s.id
            LEFT JOIN station_native_scan n ON n.server_id=s.id AND n.credential_revision=s.credential_revision
            WHERE w.workspace_id=@p0 AND station_operable(s.id) AND s.retired_at IS NULL ORDER BY s.name,s.id
            """,workspace);
        var groups=await Query(c,"""
            SELECT id,name,leader,revision,features,enabled FROM station_branch
            WHERE workspace_id=@p0 AND station_operable(leader) ORDER BY name,id
            """,workspace);
        return Results.Ok(new{groups,servers});
    }

    static async Task<IResult> BranchChange(HttpContext h,JsonElement body)
    {
        var user=Account(h);var c=Connection(h);
        var ip=h.Connection.RemoteIpAddress?.ToString();
        var action=Input.Text(body,"action",16);
        if(action is not ("preview" or "save" or "delete" or "pause" or "resume"))throw new Problem(400,"未知分服操作");
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var workspace=await Owned(c,user);
        bool create=!body.TryGetProperty("id",out _);
        Guid id=create?Guid.NewGuid():Input.Id(body,"id");
        var old=(await Query(c,"""
            SELECT b.*,ARRAY(SELECT server_id FROM station_branch_member WHERE branch_id=b.id ORDER BY server_id) AS servers
            FROM station_branch b WHERE b.id=@p0 AND workspace_id=@p1 FOR UPDATE
            """,id,workspace)).SingleOrDefault();
        if(old!=null&&(await Query(c,"SELECT 1 FROM station_branch_member WHERE branch_id=@p0 AND NOT station_operable(server_id) LIMIT 1",id)).Count!=0)
            throw new Problem(409,"组内有受限逻辑服，暂时不能调整分服组");
        if(!create&&old==null)throw new Problem(404,"分服组不存在或不在当前空间");
        if(old!=null&&(!body.TryGetProperty("revision",out var rev)||rev.ValueKind!=JsonValueKind.Number||
            !rev.TryGetInt64(out var version)||!Equals(old["revision"],version)))throw new Problem(409,"分服设置已变更，请刷新后再操作");
        if(action is "delete" or "pause" or "resume"){
            if(old==null)throw new Problem(400,"请选择已有分服组");
            if(action=="delete")await Query(c,"DELETE FROM station_branch WHERE id=@p0",id);
            else{
                if(action=="resume"&&((Guid[])old["servers"]!).Length<2)throw new Problem(409,"请先补充分服");
                await Query(c,"UPDATE station_branch SET enabled=@p1,revision=revision+1 WHERE id=@p0",id,action=="resume");
                if(action=="resume")await SyncBranchSettings(c,id,user.Id,ip);
            }
            await WriteAudit(c,user,h,workspace,"branch."+action,old,new{id},id.ToString());
            await tx.CommitAsync();
            return Results.Ok(new{id});
        }
        var name=Input.Text(body,"name",48).Trim();
        var leader=Input.Id(body,"leader");
        var servers=JsonArray(body,"servers",100).Select(v=>Guid.TryParse(v,out var g)?g:throw new Problem(400,"无效逻辑服")).Distinct().Order().ToArray();
        var features=JsonArray(body,"features",BranchFeatures.Length).Order().ToArray();
        if(features.Contains("native_bans")&&!features.Contains("bans"))
            throw new Problem(400,"同步游戏内封禁需同时开启封禁与解封。");
        if(servers.Length<2||!servers.Contains(leader))throw new Problem(400,"请选择主服和至少一个分服");
        if(features.Length==0||features.Except(BranchFeatures).Any()||features.Contains("native")&&!features.Contains("admins"))
            throw new Problem(400,"请选择有效同步项目。同步原生文件需同时开启管理员同步。");
        var targets=await Query(c,"""
            SELECT s.id,s.name,s.game_kind,m.branch_id FROM station_workspace_server w JOIN station_server s ON s.id=w.server_id
            LEFT JOIN station_branch_member m ON m.server_id=s.id
            WHERE w.workspace_id=@p0 AND s.id=ANY(@p1) AND station_operable(s.id) AND s.retired_at IS NULL ORDER BY s.id FOR SHARE OF s,w
            """,workspace,servers);
        if(targets.Count!=servers.Length)throw new Problem(403,"仅可选择本人空间的在用逻辑服");
        if(targets.Select(t=>t["game_kind"]).Distinct().Count()!=1)throw new Problem(400,"同组逻辑服需要使用相同游戏");
        if(targets[0]["game_kind"] is not "classified"&&features.Intersect(new[]{"admins","native","titles","hours","native_bans"}).Any())
            throw new Problem(400,"游戏身份及在线时长仅支持 Classified Site");
        if(targets.Any(t=>t["branch_id"] is Guid group&&group!=id))throw new Problem(409,"有逻辑服已加入其他分服组");
        if((await Query(c,"SELECT id FROM station_branch WHERE workspace_id=@p0 AND name=@p1 AND id<>@p2",workspace,name,id)).Count!=0)
            throw new Problem(409,"分服组名称已使用");
        var before=await Query(c,"SELECT server_id,account FROM station_authorized_account WHERE server_id=ANY(@p0) ORDER BY server_id,account",servers);
        await Query(c,"""
            INSERT INTO station_branch(id,workspace_id,name,leader,features) VALUES(@p0,@p1,@p2,@p3,@p4)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name,leader=excluded.leader,features=excluded.features,
                revision=station_branch.revision+1,enabled=true
            """,id,workspace,name,leader,features);
        await Query(c,"DELETE FROM station_branch_member WHERE branch_id=@p0",id);
        await Query(c,"INSERT INTO station_branch_member SELECT @p0,@p1,unnest(@p2::uuid[])",workspace,id,servers);
        var preview=await Query(c,"""
            SELECT s.id,s.name,
              ARRAY(SELECT account FROM station_authorized_account a WHERE a.server_id=s.id ORDER BY account) AS accounts,
              ARRAY(SELECT uid::text FROM station_branch_inherited i WHERE i.server_id=s.id ORDER BY uid) AS inherited,
              ARRAY(SELECT v.uid::text FROM station_branch_source v WHERE v.server_id=@p1 AND s.id<>@p1
                AND (@p2 OR NOT v.native) AND (@p3 OR (@p4 AND v.title<>'[]'))
                AND NOT EXISTS(SELECT FROM station_branch_inherited i WHERE i.server_id=s.id AND i.uid=v.uid)
                ORDER BY v.uid) AS skipped
            FROM station_server s WHERE s.id=ANY(@p0) ORDER BY s.id
            """,servers,leader,features.Contains("native"),features.Contains("admins"),features.Contains("titles"));
        foreach(var dest in preview)dest["added"]=((Guid[])dest["accounts"]!).Count(a=>!before.Any(x=>Equals(x["server_id"],dest["id"])&&Equals(x["account"],a)));
        var stamp=Digest(JsonSerializer.Serialize(new{workspace,name,leader,servers,features,preview}));
        if(action=="preview"){
            await tx.RollbackAsync();
            return Results.Ok(new{preview,stamp});
        }
        if(Input.Text(body,"stamp",64)!=stamp)throw new Problem(409,"同步范围已变化，请重新预览");
        await SyncBranchSettings(c,id,user.Id,ip);
        await WriteAudit(c,user,h,workspace,"branch.save",old,new{id,name,leader,servers,features},id.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{id});
    }

    public static async Task<string> BranchStamp(NpgsqlConnection c,Guid server)
    {
        var rows=await Query(c,"""
            SELECT p.id,p.dest,b.revision FROM station_branch_peers p JOIN station_branch b ON b.id=p.id
            WHERE p.source=@p0 AND station_operable(p.dest) AND 'bans'=ANY(p.features) ORDER BY p.dest
            """,server);
        return rows.Count==0?"":Digest(JsonSerializer.Serialize(rows));
    }

    public static async Task VerifyBranchScope(NpgsqlConnection c,Guid server,JsonElement body)
    {
        if(Input.Text(body,"branchStamp",64,false)!=await BranchStamp(c,server))
            throw new Problem(409,"分服封禁范围发生变化，请刷新页面核对后再提交");
    }

    public static async Task<string[]> BranchBanNames(NpgsqlConnection c,Guid source)
    {
        var rows=await Query(c,"""
            SELECT s.name FROM station_branch_peers p JOIN station_server s ON s.id=p.dest
            WHERE p.source=@p0 AND station_operable(p.dest) AND 'bans'=ANY(p.features) ORDER BY s.name,s.id
            """,source);
        return rows.Select(x=>(string)x["name"]!).ToArray();
    }

    // Every copy belongs to a single operation. A later independent ban of the same player is unrelated.
    public static async Task BranchBan(NpgsqlConnection c,WorkspacePrincipal? user,Guid source,
        Guid actor,Guid penalty,string player,string note,string? ip,bool revoke)
    {
        var peers=await Query(c,"""
            SELECT p.id,p.dest,s.translate,b.branch_batch FROM station_branch_peers p
            JOIN station_server s ON s.id=p.dest JOIN station_penalty b ON b.id=@p1 AND b.server_id=p.source
            WHERE p.source=@p0 AND station_operable(p.dest) AND 'bans'=ANY(p.features) AND (NOT @p2 OR
                (p.id=b.branch_id AND EXISTS(SELECT FROM station_penalty x
                    WHERE x.server_id=p.dest AND x.branch_batch=b.branch_batch AND x.revoked IS NULL)))
            ORDER BY p.dest
            """,source,penalty,revoke);
        if(peers.Count==0)return;
        if(user==null)throw new Problem(403,"启用分服同步后请通过管理台操作");
        if(!revoke)await Query(c,"UPDATE station_penalty SET branch_id=@p1,branch_batch=id WHERE id=@p0",penalty,peers[0]["id"]);
        foreach(var peer in peers){
            var dest=(Guid)peer["dest"]!;
            var role="platform";bool canOverride=true;
            if(!user.Platform){
                var access=await ServerAccess(c,user,dest,revoke?"revoke":"penalties",true)
                    ??throw new Problem(403,"缺少部分分服的操作权限，本次操作已取消");
                WorkspacePermissions.Require(access,revoke?"ban.revoke":"ban.issue");
                role=(string)access["role"]!;
                canOverride=WorkspacePermissions.CanOverride(access);
            }
            await WorkspacePermissions.CheckTarget(c,dest,actor,role,player,canOverride);
            var nativeOverride=await LiveManagement.CheckSession(c,dest,JsonSerializer.SerializeToElement(new{}),player,canOverride);
            Guid copy;
            if(revoke){
                var removed=await Query(c,"""
                    UPDATE station_penalty SET revoked=now() WHERE server_id=@p0 AND branch_batch=@p1
                        AND revoked IS NULL RETURNING id
                    """,dest,peer["branch_batch"]);
                if(removed.Count==0)continue;
                copy=(Guid)removed[0]["id"]!;
            }else{
                copy=Guid.NewGuid();
                await Query(c,"""
                    INSERT INTO station_penalty(id,server_id,actor,request_id,player,kind,original,at,expires,translation_status,branch_batch,branch_id)
                    SELECT @p1,@p2,actor,@p1,player,kind,original,at,expires,@p3,id,branch_id FROM station_penalty WHERE id=@p0
                    """,penalty,copy,dest,peer["translate"] is true?"pending":"off");
            }
            await Audit(c,dest,actor.ToString(),role,revoke?"ban.revoke":"ban.create",player,note,null,
                new{penalty=copy,branch=peer["id"],source,nativeOverride},ip);
        }
    }

    static async Task SyncBranchSettings(NpgsqlConnection c,Guid branch,Guid actor,string? ip)
    {
        var group=(await Query(c,"SELECT leader,features FROM station_branch WHERE id=@p0",branch)).Single();
        var leader=(Guid)group["leader"]!;
        var features=(string[])group["features"]!;
        if(features.Contains("templates")){
            await Cooperation.SyncTemplates(c,branch,actor.ToString(),"owner",ip,true);
            await Query(c,"""
                UPDATE station_server d SET duration_presets=s.duration_presets
                FROM station_server s,station_branch_peers p WHERE p.id=@p0 AND p.source=@p1 AND s.id=p.source AND d.id=p.dest
                """,branch,leader);
        }
        if(features.Contains("rules"))await WarningRules.SyncSnapshot(c,leader,branch,actor.ToString(),"owner",ip,true);
    }
}
