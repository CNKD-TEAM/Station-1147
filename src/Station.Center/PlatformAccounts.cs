// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using System.Text.Json;
using Npgsql;
using static Store;

static class PlatformAccounts
{
    const int PageSize=30;

    public static void Map(RouteGroupBuilder workspace)
    {
        workspace.MapGet("/accounts",Read);
        workspace.MapPost("/accounts/{target:guid}",Change);
        workspace.MapPost("/accounts/{target:guid}/password-reset",IssuePasswordReset).RequireRateLimiting("workspace-address");
    }

    static WorkspacePrincipal RequirePlatform(HttpContext h)
    {
        if(h.Items["workspace"] is not WorkspacePrincipal {Platform:true} account)
            throw new Problem(403,"仅中心平台管理员可以管理平台账号");
        return account;
    }

    static NpgsqlConnection Connection(HttpContext h)=>(NpgsqlConnection)h.Items["connection"]!;

    static async Task<IResult> IssuePasswordReset(HttpContext h,Guid target,JsonElement body,IConfiguration config)
    {
        var actor=RequirePlatform(h);
        if(target==actor.Id)throw new Problem(409,"当前账号请通过登录页的忘记密码重置");
        var c=Connection(h);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        if((await Query(c,"SELECT 1 FROM station_platform_admin WHERE account_id=@p0",actor.Id)).Count==0)
            throw new Problem(403,"中心平台权限已失效");
        await WorkspaceMfa.CheckPassword(c,actor.Id,Input.Text(body,"password",128));
        var account=await Account(c,target,true)??throw new Problem(404,"找不到目标账号");
        if(account["email"] is not string email||account["disabled_at"]!=null)
            throw new Problem(409,"仅能重置启用中的邮箱账号");
        var proof=await WorkspaceMfa.Verify(c,config,actor.Id,Input.Text(body,"otp",40,false));
        if(proof is "missing" or "invalid"){
            await tx.CommitAsync();
            throw new Problem(403,"请输入有效的动态码或一次性备用码");
        }
        var token=await WorkspaceRecovery.Issue(c,target,actor.Id.ToString(),"platform-admin",h.Connection.RemoteIpAddress?.ToString());
        var role=account["platform"] is true||account["reviewer"] is true?"platform":account["owner_enabled"] is true?"owner":"member";
        await tx.CommitAsync();
        var fragment=QueryString.Create(new[]{new KeyValuePair<string,string?>("recover",token),new("email",email)}).Value![1..];
        return Results.Ok(new{resetPath=$"/workspace.html?login={role}#{fragment}",expiresMinutes=WorkspaceRecovery.LinkLifetimeMinutes});
    }

    static async Task<IResult> Read(HttpContext h,CancellationToken _)
    {
        var principal=RequirePlatform(h);
        var query=h.Request.Query;
        var text=query["q"].ToString().Trim();
        var role=query["role"].ToString();
        var status=query["status"].ToString();
        var rawPage=query["page"].ToString();
        int page=0;
        if(text.Length>254||role is not ("" or "platform" or "reviewer" or "owner" or "member" or "legacy")||
            status is not ("" or "active" or "disabled")||
            rawPage.Length>0&&(!int.TryParse(rawPage,NumberStyles.None,CultureInfo.InvariantCulture,out page)||page>int.MaxValue/PageSize))
            throw new Problem(400,"账号查询条件无效");
        var data=await Query(Connection(h),"""
            WITH account_list AS (
              SELECT a.id,a.name,l.email,a.disabled_at,
                  EXISTS(SELECT 1 FROM station_platform_admin p WHERE p.account_id=a.id) AS platform,
                  EXISTS(SELECT 1 FROM station_reviewer r WHERE r.account_id=a.id) AS reviewer,
                  coalesce(l.owner_enabled,false) AS owner_enabled,
                  EXISTS(SELECT 1 FROM station_access g WHERE g.account_id=a.id AND g.role='owner') AS legacy_owner,
                  EXISTS(SELECT 1 FROM station_access g WHERE g.account_id=a.id AND g.role='manager') AS legacy_member,
                  (SELECT count(*) FROM station_workspace_member m WHERE m.email=l.email) AS member_scopes,
                  (SELECT count(*) FROM station_workspace_session s WHERE s.account_id=a.id AND s.expires>now()) AS sessions,
                  (SELECT w.name FROM station_workspace w WHERE w.owner_id=a.id) AS workspace
              FROM station_account a
              LEFT JOIN station_workspace_login l ON l.id=a.id AND l.scope='00000000-0000-0000-0000-000000000000'
            )
            SELECT * FROM account_list
            WHERE (@p0='' OR strpos(lower(concat_ws(' ',name,email,id::text)),lower(@p0))>0)
              AND (@p1='' OR (@p1='platform' AND platform) OR (@p1='reviewer' AND reviewer) OR (@p1='owner' AND (owner_enabled OR legacy_owner))
                OR (@p1='member' AND (member_scopes>0 OR legacy_member)) OR (@p1='legacy' AND email IS NULL))
              AND (@p2='' OR (@p2='active' AND disabled_at IS NULL) OR (@p2='disabled' AND disabled_at IS NOT NULL))
            ORDER BY platform DESC,lower(name),id
            OFFSET @p3 LIMIT @p4
            """,text,role,status,page*PageSize,PageSize+1);
        return Results.Ok(new{currentAccount=principal.Id,accounts=data.Take(PageSize),page,hasMore=data.Count>PageSize});
    }

    static async Task<IResult> Change(HttpContext h,Guid target,JsonElement body)
    {
        var actor=RequirePlatform(h);
        var action=Input.Text(body,"action",20);
        var reason=Input.AuditNote(body);
        if(action is not ("enable" or "disable" or "grant-owner" or "revoke-owner" or "grant-admin" or "revoke-admin" or "grant-reviewer" or "revoke-reviewer" or "signout" or "rename"))
            throw new Problem(400,"未知的账号操作");
        if(target==actor.Id&&action!="rename")
            throw new Problem(409,"请由另一位中心管理员变更当前账号权限或状态");

        var c=Connection(h);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        if((await Query(c,"""
            SELECT a.id FROM station_platform_admin p JOIN station_account a ON a.id=p.account_id
            WHERE a.id=@p0 AND a.disabled_at IS NULL
            """,actor.Id)).Count==0)
            throw new Problem(403,"中心平台权限已失效");
        var before=await Account(c,target,true)??throw new Problem(404,"账号不存在");

        if((action is "grant-owner" or "revoke-owner" or "grant-admin" or "revoke-admin" or "grant-reviewer" or "revoke-reviewer" or "signout")&&before["email"]==null)
            throw new Problem(409,"该账号使用历史凭据，支持启停与编辑名称");
        switch(action)
        {
            case "rename":
                await Query(c,"UPDATE station_account SET name=@p1 WHERE id=@p0",target,Input.Text(body,"name",80).Trim());
                break;
            case "enable":
                await Query(c,"UPDATE station_account SET disabled_at=NULL WHERE id=@p0",target);
                break;
            case "disable":
                await Query(c,"UPDATE station_account SET disabled_at=coalesce(disabled_at,now()) WHERE id=@p0",target);
                await ClearSessions(c,target);
                break;
            case "signout":
                await ClearSessions(c,target);
                break;
            case "grant-owner":
            case "revoke-owner":
                await Query(c,"UPDATE station_workspace_login SET owner_enabled=@p1 WHERE id=@p0",target,action=="grant-owner");
                if(action=="revoke-owner")await Query(c,"DELETE FROM station_workspace_session WHERE account_id=@p0 AND role='owner'",target);
                break;
            case "grant-admin":
            case "revoke-admin":
                var permitted=(await Query(c,"SELECT public.station_platform_set_account_role(@p0,@p1,@p2) AS allowed",actor.Id,target,action=="grant-admin")).Single();
                if(permitted["allowed"] is not true)throw new Problem(409,"该账号当前无法变更中心管理员权限");
                break;
            case "grant-reviewer":
            case "revoke-reviewer":
                var review=(await Query(c,"SELECT public.station_platform_set_reviewer(@p0,@p1,@p2) AS allowed",actor.Id,target,action=="grant-reviewer")).Single();
                if(review["allowed"] is not true)throw new Problem(409,"该账号当前无法变更审核权限");
                break;
        }

        var after=await Account(c,target);
        await Query(c,"""
            INSERT INTO station_audit(actor,role,operation,target,reason,before_data,after_data,ip)
            VALUES(@p0,'platform-admin',@p1,@p2,@p3,@p4::jsonb,@p5::jsonb,@p6::inet)
            """,actor.Id.ToString(),"account."+action,target.ToString(),reason,JsonSerializer.Serialize(before),
            JsonSerializer.Serialize(after),h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{account=after});
    }

    static async Task<Dictionary<string,object?>?> Account(NpgsqlConnection c,Guid target,bool lockRow=false)
        =>(await Query(c,"""
            SELECT a.id,a.name,a.disabled_at,l.email,coalesce(l.owner_enabled,false) AS owner_enabled,
                EXISTS(SELECT 1 FROM station_platform_admin p WHERE p.account_id=a.id) AS platform,
                EXISTS(SELECT 1 FROM station_reviewer r WHERE r.account_id=a.id) AS reviewer,
                (SELECT count(*) FROM station_workspace_session s WHERE s.account_id=a.id AND s.expires>now()) AS sessions
            FROM station_account a LEFT JOIN station_workspace_login l ON l.id=a.id AND l.scope='00000000-0000-0000-0000-000000000000'
            WHERE a.id=@p0
            """+(lockRow?" FOR UPDATE OF a":""),target)).SingleOrDefault();

    static Task ClearSessions(NpgsqlConnection c,Guid account)=>
        Query(c,"DELETE FROM station_workspace_session WHERE account_id=@p0",account);
}
