// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

static class CooperativeBans
{
    public sealed record Scope(Guid Group, Guid[] Servers, string[] Names, bool Issue, bool Revoke);

    // Authorize every destination independently. Cooperation by itself never delegates ownership.
    public static async Task<Scope?> Preview(NpgsqlConnection c, WorkspacePrincipal? user, Guid source)
    {
        if(user==null)return null;
        var rows=await Query(c,"""
            SELECT a.sync_group,b.id,b.name FROM station_server a
            JOIN station_workspace_server wa ON wa.server_id=a.id
            JOIN station_workspace_server wb ON wb.workspace_id=wa.workspace_id
            JOIN station_server b ON b.id=wb.server_id AND station_operable(b.id) AND b.sync_group=a.sync_group AND b.game_kind=a.game_kind
            WHERE a.id=@p0 AND a.sync_enabled AND b.sync_enabled AND a.retired_at IS NULL AND b.retired_at IS NULL
            ORDER BY b.name,b.id
            """,source);
        if(rows.Count<2)return null;
        bool issue=true,revoke=true;
        foreach(var row in rows)
        {
            var access=await WorkspaceAdmin.ServerAccess(c,user,(Guid)row["id"]!,"ban-scope",false);
            if(access==null)return null;
            if(access["role"] is "owner")continue;
            if(access.GetValueOrDefault("permissions") is not string[] keys||!keys.Contains("ban.sync"))return null;
            issue&=keys.Contains("ban.issue");
            revoke&=keys.Contains("ban.revoke");
        }
        return new((Guid)rows[0]["sync_group"]!,rows.Select(r=>(Guid)r["id"]!).ToArray(),
            rows.Select(r=>(string)r["name"]!).ToArray(),issue,revoke);
    }

    static bool Matches(JsonElement choice, Guid group, Guid[] servers)
    {
        if(choice.ValueKind!=JsonValueKind.Object || Input.Id(choice,"group")!=group ||
           !choice.TryGetProperty("servers",out var ids)||ids.ValueKind!=JsonValueKind.Array||
           ids.GetArrayLength()!=servers.Length)return false;
        var pending=servers.ToHashSet();
        return ids.EnumerateArray().All(x=>x.ValueKind==JsonValueKind.String&&x.TryGetGuid(out var id)&&pending.Remove(id))&&pending.Count==0;
    }

    public static async Task CheckRetry(NpgsqlConnection c,Dictionary<string,object?> prior,JsonElement body)
    {
        var selected=body.TryGetProperty("cooperation",out var choice);
        if(!selected&&prior["coop_batch"]==null)return;
        if(selected&&prior["coop_group"] is Guid group&&Equals(prior["coop_batch"],prior["id"]))
        {
            var copies=await Query(c,"SELECT server_id FROM station_penalty WHERE coop_batch=@p0",prior["id"]);
            if(Matches(choice,group,copies.Select(r=>(Guid)r["server_id"]!).ToArray()))return;
        }
        throw new Problem(409,"请求编号已用于不同的封禁范围");
    }

    public static async Task Apply(NpgsqlConnection c, WorkspacePrincipal? user, Guid source,Guid actor,
        Guid penalty,JsonElement choice,string player,string reason,string? ip,bool revoke)
    {
        var scope=await Preview(c,user,source);
        if(scope==null || !(revoke?scope.Revoke:scope.Issue))
            throw new Problem(403,"需要同一服主名下至少两个同步中的同游戏服，并在各服具备合作组及对应封禁权限");
        if(!Matches(choice,scope.Group,scope.Servers))throw new Problem(409,"合作组范围已变更，请刷新后重新确认");
        Guid batch=penalty;
        if(revoke)
        {
            var linked=await Query(c,"""
                SELECT p.server_id,p.coop_batch FROM station_penalty p JOIN station_penalty origin
                ON origin.coop_batch=p.coop_batch WHERE origin.id=@p0 AND origin.coop_group=@p1
                """,penalty,scope.Group);
            if(!Matches(choice,scope.Group,linked.Select(r=>(Guid)r["server_id"]!).ToArray()))
                throw new Problem(409,"原封禁范围与当前合作组不一致，请在各服分别解封");
            batch=(Guid)linked[0]["coop_batch"]!;
        }
        else await Query(c,"UPDATE station_penalty SET coop_batch=id,coop_group=@p1 WHERE id=@p0",penalty,scope.Group);

        foreach(var dest in scope.Servers.Where(x=>x!=source))
        {
            var access=await WorkspaceAdmin.ServerAccess(c,user!,dest,revoke?"revoke":"penalties",true)
                ??throw new Problem(403,"合作服权限已变更");
            var role=(string)access["role"]!;
            var canOverride=WorkspacePermissions.CanOverride(access);
            await WorkspacePermissions.CheckTarget(c,dest,actor,role,player,canOverride);
            var nativeOverride=await LiveManagement.CheckSession(c,dest,JsonSerializer.SerializeToElement(new{}),player,canOverride);
            Guid copy;
            if(revoke)
            {
                var updated=await Query(c,"UPDATE station_penalty SET revoked=now() WHERE server_id=@p0 AND coop_batch=@p1 AND revoked IS NULL RETURNING id",dest,batch);
                if(updated.Count==0)continue;
                copy=(Guid)updated[0]["id"]!;
            }
            else
            {
                copy=Guid.NewGuid();
                await Query(c,"""
                    INSERT INTO station_penalty(id,server_id,actor,request_id,player,kind,original,at,expires,translation_status,coop_batch,coop_group)
                    SELECT @p1,@p2,actor,@p1,player,'ban',original,at,expires,@p3,id,coop_group FROM station_penalty WHERE id=@p0
                    """,penalty,copy,dest,access["translate"] is true?"pending":"off");
            }
            await Audit(c,dest,actor.ToString(),role,revoke?"ban.revoke":"ban.create",player,reason,null,
                new{penalty=copy,batch,source,nativeOverride},ip);
        }
    }
}
