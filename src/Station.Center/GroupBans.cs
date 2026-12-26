// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

static class GroupBans
{
    public static void Map(RouteGroupBuilder workspace)
    {
        workspace.MapGet("/ban-groups",(Delegate)Read);
        workspace.MapPost("/ban-groups",Save);
        workspace.MapGet("/ban-groups/{group:guid}/penalties",List);
        workspace.MapPost("/ban-groups/{group:guid}/penalties",Change);
    }

    static NpgsqlConnection Connection(HttpContext h)=>(NpgsqlConnection)h.Items["connection"]!;
    static WorkspacePrincipal Actor(HttpContext h)=>(WorkspacePrincipal)h.Items["workspace"]!;

    static async Task<Guid> Owner(HttpContext h)
    {
        var actor=Actor(h);
        if(actor.Role!="owner")throw new Problem(403,"仅服主可管理自己范围内的服务器组封禁");
        return (await Query(Connection(h),"""
            SELECT w.id FROM station_workspace w JOIN station_workspace_login l ON l.id=w.owner_id
            JOIN station_account a ON a.id=l.id
            WHERE w.owner_id=@p0 AND l.owner_enabled AND a.disabled_at IS NULL
            """,actor.Id)).SingleOrDefault()?["id"] as Guid? ??throw new Problem(403,"服主管理范围不可用");
    }

    static async Task<IResult> Read(HttpContext h)
    {
        var workspace=await Owner(h);
        return Results.Ok(await Query(Connection(h),"""
            SELECT g.id,g.name,g.game_kind,ARRAY(SELECT gs.server_id FROM station_ban_group_server gs WHERE gs.group_id=g.id ORDER BY gs.server_id) AS servers
            FROM station_ban_group g WHERE g.workspace_id=@p0 AND NOT EXISTS(SELECT FROM station_ban_group_server x WHERE x.group_id=g.id AND NOT station_operable(x.server_id)) ORDER BY g.name,g.id
            """,workspace));
    }

    static async Task<IResult> Save(HttpContext h,JsonElement body)
    {
        var c=Connection(h);
        var actor=Actor(h);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var scope=await Owner(h);
        var name=Input.Text(body,"name",70).Trim();
        if(!body.TryGetProperty("servers",out var values)||values.ValueKind!=JsonValueKind.Array||values.GetArrayLength() is <1 or >64)
            throw new Problem(400,"请选择 1 到 64 个逻辑服");
        var servers=new HashSet<Guid>();
        foreach(var value in values.EnumerateArray()){
            if(value.ValueKind!=JsonValueKind.String||!value.TryGetGuid(out var sid))throw new Problem(400,"逻辑服标识无效");
            servers.Add(sid);
        }
        var matching=await Query(c,"""
            SELECT s.id,s.game_kind FROM station_workspace_server ws JOIN station_server s ON s.id=ws.server_id
            WHERE ws.workspace_id=@p0 AND station_operable(s.id) AND s.id=ANY(@p1)
            """,scope,servers.ToArray());
        if(matching.Count!=servers.Count)throw new Problem(403,"包含超出管理范围的逻辑服");
        var kind=(string)matching[0]["game_kind"]!;
        if(matching.Any(row=>!Equals(row["game_kind"],kind)))throw new Problem(400,"同组逻辑服必须使用同一种游戏");
        var updating=body.TryGetProperty("id",out var idValue)&&idValue.ValueKind!=JsonValueKind.Null;
        var id=updating?Input.Id(body,"id"):Guid.NewGuid();
        var before=(await Query(c,"""
            SELECT g.name,g.game_kind,ARRAY(SELECT gs.server_id FROM station_ban_group_server gs WHERE gs.group_id=g.id ORDER BY gs.server_id) AS servers
            FROM station_ban_group g WHERE g.id=@p0 AND g.workspace_id=@p1 AND NOT EXISTS(SELECT FROM station_ban_group_server x WHERE x.group_id=g.id AND NOT station_operable(x.server_id)) FOR UPDATE
            """,id,scope)).SingleOrDefault();
        if(updating&&(before==null||!Equals(before["game_kind"],kind)))throw new Problem(409,"该分组不存在或游戏类型无法变更");
        if((await Query(c,"SELECT 1 FROM station_ban_group WHERE workspace_id=@p0 AND name=@p1 AND id<>@p2",scope,name,id)).Count>0)
            throw new Problem(409,"已有同名服务器组");
        await Query(c,"""
            INSERT INTO station_ban_group(id,workspace_id,name,game_kind) VALUES(@p0,@p1,@p2,@p3)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name
            """,id,scope,name,kind);
        await Query(c,"DELETE FROM station_ban_group_server WHERE group_id=@p0",id);
        await Query(c,"INSERT INTO station_ban_group_server SELECT @p0,unnest(@p1::uuid[])",id,servers.ToArray());
        await Query(c,"""
            INSERT INTO station_audit(workspace_id,actor,role,operation,target,reason,before_data,after_data,ip)
            VALUES(@p0,@p1,'owner','ban.group.configure',@p2,'',@p3::jsonb,@p4::jsonb,@p5::inet)
            """,scope,actor.Id.ToString(),id.ToString(),JsonSerializer.Serialize(before),
            JsonSerializer.Serialize(new{id,name,kind,servers}),h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{id});
    }

    static async Task<IResult> List(HttpContext h,Guid group)
    {
        var scope=await Owner(h);
        return Results.Ok(await Query(Connection(h),"""
            SELECT p.id,p.player,p.original,p.english,p.translation_status,p.at,p.expires,p.revoked,a.name AS actor_name,
                (SELECT n.nickname FROM station_player_name n JOIN station_ban_group_server gs ON gs.server_id=n.server_id
                    WHERE gs.group_id=p.ban_group_id AND n.player=p.player ORDER BY n.seen DESC,n.server_id LIMIT 1) AS nickname
            FROM station_visible_penalty p JOIN station_account a ON a.id=p.actor
            JOIN station_ban_group g ON g.id=p.ban_group_id WHERE g.id=@p0 AND g.workspace_id=@p1 AND NOT EXISTS(SELECT FROM station_ban_group_server x WHERE x.group_id=g.id AND NOT station_operable(x.server_id))
            ORDER BY p.at DESC,p.id LIMIT 200
            """,group,scope));
    }

    static async Task<IResult> Change(HttpContext h,Guid group,JsonElement body)
    {
        var c=Connection(h);
        var actor=Actor(h);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var scope=await Owner(h);
        var target=(await Query(c,"""
            SELECT s.id,s.game_kind,s.translate FROM station_ban_group g JOIN station_ban_group_server gs ON gs.group_id=g.id
            JOIN station_server s ON s.id=gs.server_id WHERE g.id=@p0 AND g.workspace_id=@p1 AND NOT EXISTS(SELECT FROM station_ban_group_server x WHERE x.group_id=g.id AND NOT station_operable(x.server_id)) ORDER BY s.id LIMIT 1
            """,group,scope)).SingleOrDefault()??throw new Problem(404,"找不到所属服务器组");
        var action=Input.Text(body,"action",10);
        var source=(Guid)target["id"]!;
        if(action=="revoke"){
            var id=Input.Id(body,"penaltyId");
            var before=(await Query(c,"SELECT id,player,revoked FROM station_penalty WHERE id=@p0 AND ban_group_id=@p1",id,group)).SingleOrDefault()
                ??throw new Problem(404,"找不到这条组封禁");
            if(before["revoked"]==null){
                var after=(await Query(c,"UPDATE station_penalty SET revoked=now() WHERE id=@p0 RETURNING revoked",id)).Single();
                await Audit(c,source,actor.Id.ToString(),"owner","ban.group.revoke",(string)before["player"]!,"",before,
                    new{id,group,after},h.Connection.RemoteIpAddress?.ToString());
            }
            await tx.CommitAsync();
            return Results.Ok(new{id});
        }
        if(action!="ban")throw new Problem(400,"组封禁操作无效");
        var player=PlayerIdentity.ForGame(Input.Text(body,"player",128),(string)target["game_kind"]!);
        var original=Input.Text(body,"original").Trim();
        var request=Input.Id(body,"requestId");
        DateTime? expires=null;
        if(body.TryGetProperty("expires",out var expiry)&&expiry.ValueKind!=JsonValueKind.Null){
            if(expiry.ValueKind!=JsonValueKind.String||!expiry.TryGetDateTimeOffset(out var timestamp))throw new Problem(400,"到期时间无效");
            expires=timestamp.UtcDateTime;
        }
        var previous=(await Query(c,"""
            SELECT id,player,original,expires FROM station_penalty WHERE ban_group_id=@p0 AND actor=@p1 AND request_id=@p2
            """,group,actor.Id,request)).SingleOrDefault();
        if(previous!=null){
            if(!Equals(previous["player"],player)||!Equals(previous["original"],original)||!Equals(previous["expires"],expires))
                throw new Problem(409,"请求编号已被其他操作使用");
            return Results.Ok(new{id=previous["id"]});
        }
        if(expires.HasValue&&expires<=DateTime.UtcNow)throw new Problem(400,"到期时间必须晚于当前时间");
        var penalty=Guid.NewGuid();
        await Query(c,"""
            INSERT INTO station_penalty(id,server_id,actor,request_id,player,kind,original,expires,translation_status,ban_group_id)
            VALUES(@p0,@p1,@p2,@p3,@p4,'ban',@p5,@p6,@p7,@p8)
            """,penalty,source,actor.Id,request,player,original,expires,(bool)target["translate"]!?"pending":"off",group);
        await Audit(c,source,actor.Id.ToString(),"owner","ban.group.create",player,original,null,
            new{penalty,group,expires},h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{id=penalty});
    }
}

