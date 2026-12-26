// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using static Store;

static class WorkspaceLifecycle
{
    public static void Map(RouteGroupBuilder workspace)
    {
        workspace.MapGet("/sessions",(Delegate)Sessions);
        workspace.MapPost("/sessions/{session:guid}/revoke",RevokeSession);
        workspace.MapGet("/nodes/{server:guid}/credential",NodeCredential);
        workspace.MapPost("/nodes/{server:guid}/credential",ChangeCredential);
        workspace.MapGet("/hosts",(Delegate)Hosts);
        workspace.MapPost("/hosts",CreateHost);
        workspace.MapPost("/nodes/{server:guid}/host",AssignHost);
    }

    static WorkspacePrincipal Actor(HttpContext h)=>(WorkspacePrincipal)h.Items["workspace"]!;
    static NpgsqlConnection Db(HttpContext h)=>(NpgsqlConnection)h.Items["connection"]!;

    static async Task<IResult> Sessions(HttpContext h)=>Results.Ok(await Query(Db(h),"""
        SELECT s.session_id,s.created_at,s.expires,s.role,w.name AS workspace,s.client_label,
            s.token_hash=@p1 AS current
        FROM station_workspace_session s LEFT JOIN station_workspace w ON w.id=s.context_id
        WHERE s.account_id=@p0 AND s.expires>now() ORDER BY current DESC,s.expires DESC LIMIT 200
        """,Actor(h).Id,WorkspaceAuth.CurrentSession(h)));

    static async Task<IResult> RevokeSession(HttpContext h,Guid session)
    {
        var c=Db(h);
        var actor=Actor(h);
        await using var tx=await c.BeginTransactionAsync();
        var rows=await Query(c,"""
            DELETE FROM station_workspace_session WHERE account_id=@p0 AND session_id=@p1 AND token_hash<>@p2
            RETURNING session_id,role,expires
            """,actor.Id,session,WorkspaceAuth.CurrentSession(h));
        if(rows.Count==0)throw new Problem(404,"会话不存在，当前会话请使用退出账号");
        await Query(c,"""
            INSERT INTO station_audit(actor,role,operation,target,reason,before_data,ip)
            VALUES(@p0,@p1,'account.session.revoke',@p2,'',@p3::jsonb,@p4::inet)
            """,actor.Id.ToString(),actor.Role,session.ToString(),JsonSerializer.Serialize(rows[0]),h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.NoContent();
    }

    static async Task<Dictionary<string,object?>> Node(HttpContext h,Guid server,bool locked)
    {
        var actor=Actor(h);
        if(!actor.Platform&&actor.Role!="owner")throw new Problem(403,"没有管理节点凭据的权限");
        return (await Query(Db(h),"""
            SELECT s.id,s.name,s.deploy_mode,s.deploy_revision,s.game_kind,s.credential_revision AS revision,s.credential_changed_at AS changed_at,
                n.server_id IS NOT NULL AS issued,s.last_poll,s.acknowledged_at
            FROM station_server s LEFT JOIN station_node_credential n ON n.server_id=s.id
            LEFT JOIN station_workspace_server ws ON ws.server_id=s.id LEFT JOIN station_workspace w ON w.id=ws.workspace_id
            JOIN station_account a ON a.id=@p1 AND a.disabled_at IS NULL
            WHERE s.id=@p0 AND s.retired_at IS NULL AND (@p2 OR (NOT s.center_locked AND (NOT s.ever_connected OR station_plugin_ok(s.id))))
              AND ((@p2 AND EXISTS(SELECT 1 FROM station_platform_admin p WHERE p.account_id=@p1)) OR
                 (w.owner_id=@p1 AND EXISTS(SELECT 1 FROM station_workspace_login l WHERE l.id=@p1 AND l.owner_enabled)))
            """+(locked?" FOR UPDATE OF s":""),server,actor.Id,actor.Platform)).SingleOrDefault()
            ??throw new Problem(403,"没有管理该逻辑服凭据的权限");
    }

    static async Task<IResult> NodeCredential(HttpContext h,Guid server)=>Results.Ok(await Node(h,server,false));

    static async Task<Guid> HostScope(HttpContext h)=>
        (await Query(Db(h),"""
            SELECT w.id FROM station_workspace w JOIN station_workspace_login l ON l.id=w.owner_id
            JOIN station_account a ON a.id=l.id WHERE w.owner_id=@p0 AND @p1='owner' AND l.owner_enabled AND a.disabled_at IS NULL
            """,Actor(h).Id,Actor(h).Role)).SingleOrDefault()?["id"] as Guid? ??throw new Problem(403,"需要服主管理权限");

    static async Task<IResult> Hosts(HttpContext h)=>Results.Ok(await Query(Db(h),"""
        SELECT n.id,n.name,n.created_at,count(s.id) AS instances,max(s.last_poll) AS last_poll
        FROM station_node_host n LEFT JOIN station_server s ON s.node_id=n.id AND station_operable(s.id) WHERE n.workspace_id=@p0
        GROUP BY n.id ORDER BY n.name,n.id
        """,await HostScope(h)));

    static async Task<IResult> CreateHost(HttpContext h,JsonElement body)
    {
        var c=Db(h);
        await using var tx=await c.BeginTransactionAsync();
        var workspace=await HostScope(h);
        var id=Guid.NewGuid();
        var name=Input.Text(body,"name",70).Trim();
        if((await Query(c,"""
            INSERT INTO station_node_host(id,workspace_id,name) VALUES(@p0,@p1,@p2) ON CONFLICT(workspace_id,name) DO NOTHING RETURNING id
            """,id,workspace,name)).Count==0)throw new Problem(409,"已有同名主机");
        await Query(c,"""
            INSERT INTO station_audit(workspace_id,actor,role,operation,target,reason,after_data,ip)
            VALUES(@p0,@p1,'owner','node.host.register',@p2,'',jsonb_build_object('name',@p3::text),@p4::inet)
            """,workspace,Actor(h).Id.ToString(),id.ToString(),name,h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{id});
    }

    static async Task<IResult> AssignHost(HttpContext h,Guid server,JsonElement body)
    {
        var c=Db(h);
        await using var tx=await c.BeginTransactionAsync();
        var workspace=await HostScope(h);
        Guid? target=body.TryGetProperty("nodeId",out var raw)&&raw.ValueKind!=JsonValueKind.Null?Input.Id(body,"nodeId"):null;
        var row=(await Query(c,"""
            SELECT s.node_id FROM station_server s JOIN station_workspace_server ws ON ws.server_id=s.id
            WHERE s.id=@p0 AND station_operable(s.id) AND ws.workspace_id=@p1 FOR UPDATE OF s
            """,server,workspace)).SingleOrDefault()??throw new Problem(403,"没有该逻辑服的管理权限");
        if(target.HasValue&&(await Query(c,"SELECT 1 FROM station_node_host WHERE id=@p0 AND workspace_id=@p1",target,workspace)).Count==0)
            throw new Problem(403,"该主机超出服主管理范围");
        if(!Equals(target,row["node_id"])){
            await Query(c,"UPDATE station_server SET node_id=@p1 WHERE id=@p0",server,target);
            await Audit(c,server,Actor(h).Id.ToString(),"owner","node.host.assign",server.ToString(),"",row,new{nodeId=target},h.Connection.RemoteIpAddress?.ToString());
        }
        await tx.CommitAsync();
        return Results.Ok(new{nodeId=target});
    }

    static async Task<IResult> ChangeCredential(HttpContext h,Guid server,JsonElement body)
    {
        h.Response.Headers.CacheControl="no-store";
        var action=Input.Text(body,"action",10);
        if(action is not ("rotate" or "revoke")||!body.TryGetProperty("revision",out var revision)||revision.ValueKind!=JsonValueKind.Number||!revision.TryGetInt64(out var expected))
            throw new Problem(400,"节点凭据操作无效");
        var c=Db(h);
        await using var tx=await c.BeginTransactionAsync();
        var (token,after)=await ApplyCredential(h,server,action,expected);
        await tx.CommitAsync();
        return Results.Ok(new{serverId=server,nodeToken=token,credential=after});
    }

    // The caller commits only after all dependent work (including packaging) succeeds.
    internal static async Task<(string? Token,Dictionary<string,object?> After)> ApplyCredential(HttpContext h,Guid server,string action,long expected)
    {
        var c=Db(h);
        var actor=Actor(h);
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var before=await Node(h,server,true);
        if(!Equals(before["revision"],expected))throw new Problem(409,"凭据已变更，请刷新后重试");
        if(action=="revoke"&&before["issued"] is false)throw new Problem(409,"凭据已撤销");
        string? token=null;
        if(action=="rotate"){
            token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await Query(c,"""
                INSERT INTO station_node_credential(server_id,token_hash) VALUES(@p0,@p1)
                ON CONFLICT(server_id) DO UPDATE SET token_hash=excluded.token_hash
                """,server,Digest(token));
        }else await Query(c,"DELETE FROM station_node_credential WHERE server_id=@p0",server);
        // Capture the result on the authorized, locked row. Clearing the heartbeat below
        // deliberately makes the version unknown until the new credential connects.
        var updated=(await Query(c,"""
            UPDATE station_server SET credential_revision=credential_revision+1,credential_changed_at=now(),last_poll=NULL,
                acknowledged_at=NULL,acknowledged_boot=NULL,policy_digest=NULL,applied_bans='{}' WHERE id=@p0
            RETURNING credential_revision AS revision, credential_changed_at AS changed_at
            """,server)).Single();
        await Query(c,"DELETE FROM station_live WHERE server_id=@p0",server);
        await PluginPolicy.ResetBinding(c,server,false);
        var after=new Dictionary<string,object?>(before){
            ["revision"]=updated["revision"],["changed_at"]=updated["changed_at"],["issued"]=token!=null,
            ["last_poll"]=null,["acknowledged_at"]=null
        };
        await Audit(c,server,actor.Id.ToString(),actor.Role,"node.credential."+action,server.ToString(),"",before,after,h.Connection.RemoteIpAddress?.ToString());
        return (token,after);
    }
}
