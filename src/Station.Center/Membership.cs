// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using static Store;

static class Membership
{
    public static async Task<object> Read(NpgsqlConnection c,Guid server,string role)
    {
        if(role!="owner")throw new Problem(403,"仅服主可查看成员配置");
        return await Query(c,"""
            SELECT a.id,a.name,m.role FROM station_access m JOIN station_account a ON a.id=m.account_id
            WHERE m.server_id=@p0 ORDER BY m.role='owner' DESC,a.name
            """,server);
    }

    public static async Task<object> Change(NpgsqlConnection c,Guid server,Guid actor,string role,JsonElement data,string? ip)
    {
        if(role!="owner")throw new Problem(403,"仅服主可管理成员");
        string action=Input.Text(data,"action",16),reason=Input.AuditNote(data);
        if(action is not("create" or "set" or "remove"))throw new Problem(400,"未知成员操作");
        var member=action=="create"?Guid.NewGuid():Input.Id(data,"account");
        string? assigned=action=="remove"?null:Input.Text(data,"role",16);
        if(assigned!=null&&assigned is not("owner" or "manager"))throw new Problem(400,"未知管理角色");
        string? token=null;
        if(action=="create"){
            token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await Query(c,"INSERT INTO station_account(id,name,token_hash) VALUES(@p0,@p1,@p2)",member,Input.Text(data,"name",80),Digest(token));
        }else if((await Query(c,"SELECT 1 FROM station_account WHERE id=@p0",member)).Count==0)
            throw new Problem(404,"中心账号不存在");
        var before=(await Query(c,"SELECT role FROM station_access WHERE account_id=@p0 AND server_id=@p1",member,server)).SingleOrDefault();
        if(Equals(before?["role"],"owner")&&assigned!="owner"&&
           (await Query(c,"SELECT 1 FROM station_access WHERE server_id=@p0 AND account_id<>@p1 AND role='owner' LIMIT 1",server,member)).Count==0)
            throw new Problem(409,"每个逻辑服至少保留一名服主");
        if(action=="remove"){
            if(before==null)throw new Problem(404,"该账号不是本服成员");
            await Query(c,"DELETE FROM station_access WHERE account_id=@p0 AND server_id=@p1",member,server);
        } else await Query(c,"""
            INSERT INTO station_access(account_id,server_id,role) VALUES(@p0,@p1,@p2)
            ON CONFLICT(account_id,server_id) DO UPDATE SET role=excluded.role
            """,member,server,assigned);
        await Audit(c,server,actor.ToString(),role,"membership."+action,member.ToString(),reason,before,
            assigned==null?null:new{account=member,role=assigned},ip);
        return new{account=member,role=assigned,token};
    }
}
