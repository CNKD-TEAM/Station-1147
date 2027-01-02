// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;
using System.IO.Compression;
using System.Text.Json;
using Npgsql;
using static Store;

static partial class WorkspaceAdmin
{
    static readonly string[] Permissions=WorkspacePermissions.Keys;

    public static async Task GrantPlatform(NpgsqlConnection c,string email)
    {
        await using var tx=await c.BeginTransactionAsync();
        var account=(await Query(c,"SELECT id FROM station_workspace_login WHERE scope=@p0 AND email=@p1",
            Guid.Empty,WorkspaceAuth.Email(email))).SingleOrDefault() ?? throw new InvalidOperationException("没有匹配的已验证平台账号");
        var id=(Guid)account["id"]!;
        await Query(c,"INSERT INTO station_platform_admin VALUES(@p0) ON CONFLICT DO NOTHING",id);
        await Query(c,"INSERT INTO station_reviewer VALUES(@p0) ON CONFLICT DO NOTHING",id);
        await Query(c,"INSERT INTO station_audit(actor,role,operation,target,reason) VALUES('local-provision','operator','workspace.platform.grant',@p0,'授权已验证的平台账号')",id.ToString());
        await tx.CommitAsync();
    }

    public static async Task ImportServer(NpgsqlConnection c,string email,Guid server)
    {
        await using var tx=await c.BeginTransactionAsync();
        var row=(await Query(c,"""
            SELECT w.id,w.owner_id FROM station_workspace w JOIN station_workspace_login l ON l.id=w.owner_id
            WHERE l.scope=@p0 AND l.email=@p1
            """,Guid.Empty,WorkspaceAuth.Email(email))).SingleOrDefault() ?? throw new InvalidOperationException("先注册服主账号并创建管理范围");
        var space=(Guid)row["id"]!;
        var linked=await Query(c,"""
            INSERT INTO station_workspace_server(server_id,workspace_id)
            SELECT id,@p1 FROM station_server WHERE id=@p0 ON CONFLICT(server_id) DO NOTHING RETURNING server_id
            """,server,space);
        if(linked.Count==0)throw new InvalidOperationException("逻辑服不存在或已归属一个服主");
        await Audit(c,server,"local-provision","operator","workspace.server.import",space.ToString(),"运维迁移已有逻辑服",null,space,null);
        await tx.CommitAsync();
    }

    public static void Map(WebApplication app)
    {
        var workspace=app.MapGroup("/workspace/admin");
        workspace.AddEndpointFilter(async (call,next)=>
        {
            var h=call.HttpContext;
            h.Response.Headers.CacheControl="no-store";
            if(!WorkspaceAuth.IsClient(h))return Results.StatusCode(403);
            var db=h.RequestServices.GetRequiredService<NpgsqlDataSource>();
            await using var c=await db.OpenConnectionAsync();
            var principal=await WorkspaceAuth.ResolveSession(c,h);
            if(principal==null)return Results.StatusCode(401);
            h.Items["workspace"]=principal;
            h.Items["connection"]=c;
            try { return await next(call); }
            catch(Problem p){return Results.Json(new{error=p.Message},statusCode:p.Status);}
        });
        workspace.MapGet("/overview",Overview);
        PluginMarket.Map(app,workspace);
        DeveloperDesk.Map(app,workspace);
        VoiceDesk.Map(app,workspace);
        workspace.MapPost("/native-renew",(Delegate)NativeSessions.Renew);
        MapCommunity(app,workspace);
        workspace.MapGet("/branches",BranchOverview);
        workspace.MapPost("/branches",BranchChange);
        workspace.MapGet("/v2/live",LiveRoster);
        workspace.MapGet("/languages",TranslationDesk.Languages);
        workspace.MapPost("/translate",TranslationDesk.Translate);
        workspace.MapPost("/translation-settings",TranslationDesk.Configure);
        workspace.MapPost("/translation-retry/{server:guid}",TranslationDesk.Retry);
        workspace.MapGet("/v2/audit-context",AuditAccess.Context);
        Fleet.Map(workspace);
        workspace.MapGet("/v2/players",PlayerCatalog.List);
        workspace.MapGet("/v2/players/{uid}",PlayerCatalog.Profile);
        workspace.MapGet("/player-archive",(Delegate)PlayerHistory.Archive);
        workspace.MapGet("/player-directory",(Delegate)PlayerHistory.Directory);
        workspace.MapGet("/game-logs",(Delegate)LogQueries.WorkspaceGame);
        workspace.MapGet("/audit",async (HttpContext h)=>{
            var account=Account(h);
            var query=h.Request.Query;
            var filter=query["server"].ToString();
            Guid? server=null;
            if(filter.Length>0){
                if(!Guid.TryParse(filter,out var parsed))throw new Problem(400,"服务器 ID 无效");
                server=parsed;
            }
            var c=Connection(h);
            Guid? scope=null;
            var workspaceFilter=query["workspace"].ToString();
            if(workspaceFilter.Length>0){
                if(!account.Platform&&!account.Reviewer)throw new Problem(403,"此入口仅允许查看当前授权范围");
                if(!Guid.TryParse(workspaceFilter,out var parsed))throw new Problem(400,"管理范围 ID 无效");
                scope=parsed;
            }
            if(account.Role=="owner"){
                scope=await Owned(c,account);
                if(server.HasValue&&await ServerAccess(c,account,server.Value,"audit",false)==null)
                    throw new Problem(403,"账号没有该逻辑服的审计权限");
            }else if(!account.Platform&&!account.Reviewer){
                if(!server.HasValue)throw new Problem(403,"请选择有审计权限的逻辑服");
                if(await ServerAccess(c,account,server.Value,"audit",false)==null)
                    throw new Problem(403,"账号没有该逻辑服的审计权限");
            }
            var rows=await LogQueries.AuditRows(c,server,query,51,scope);
            return Results.Ok(new{rows=rows.Take(50),next=rows.Count>50?rows[49]["seq"]:null});
        });
        workspace.MapGet("/audit/servers",async(HttpContext h)=>{
            var account=Account(h);
            if(!account.Platform&&!account.Reviewer)throw new Problem(403,"需要站点级审计权限");
            return Results.Ok(await Query(Connection(h),"SELECT id,name FROM station_server ORDER BY name,id"));
        });
        workspace.MapGet("/audit/export",async (HttpContext h)=>{
            var account=Account(h);
            var c=Connection(h);
            if(!Guid.TryParse(h.Request.Query["server"],out var server))throw new Problem(400,"请选择要导出的逻辑服");
            if(!account.Platform&&(await ServerAccess(c,account,server,"audit-export",false)==null||
                await ServerAccess(c,account,server,"audit",false)==null))
                throw new Problem(403,"没有导出该逻辑服审计的权限");
            await using var tx=await c.BeginTransactionAsync();
            var download=await LogQueries.Export(c,server,account.Id,account.Role,h);
            await tx.CommitAsync();
            return download;
        });
        workspace.MapPost("/create",Create);
        workspace.MapPost("/server",Enroll);
        workspace.MapPost("/server/{server:guid}/name",RenameServer);
        workspace.MapPost("/server/{server:guid}/deployment",SaveDeployment);
        workspace.MapPost("/server/{server:guid}/installer",Installer);
        app.MapPost("/station/setup/exchange",ExchangeInstaller);
        workspace.MapPost("/package",Package);
        workspace.MapGet("/native/{server:guid}",NativePreview);
        workspace.MapPost("/native/{server:guid}",NativeApply);
        workspace.MapPost("/group",SetGroup);
        workspace.MapPost("/member",SetMember);
        PlatformAccounts.Map(workspace);
        SiteSettings.Map(workspace);
        WorkspaceLifecycle.Map(workspace);
        PlatformAlerts.Map(workspace);
        WorkspaceMfa.Map(workspace);
        GroupBans.Map(workspace);
        workspace.MapPost("/context",async (HttpContext h,JsonElement body)=>{
            await WorkspaceAuth.SelectMemberSpace(Connection(h),h,Account(h),Input.Id(body,"context"));
            return Results.Ok(new{selected=true});
        });
    }

    static async Task<IResult> Overview(HttpContext h,CancellationToken _)
    {
        var c=Connection(h);
        var account=Account(h);
        var space=await FindSpace(c,account);
        var site=await SiteSettings.Policy(c);
        var servers=Array.Empty<Dictionary<string,object?>>();
        var groups=Array.Empty<Dictionary<string,object?>>();
        var members=Array.Empty<Dictionary<string,object?>>();
        var granted=Array.Empty<string>();
        if(space!=null)
        {
            var id=(Guid)space["id"]!;
            var isOwner=Equals(account.Id,space["owner_id"]);
            servers=(await Query(c,"""
                SELECT s.id,s.name,s.game_kind,s.last_poll,s.node_id,n.name AS host_name,l.plugin_version,l.game_state->>'round' AS round_state,
                    EXISTS(SELECT 1 FROM station_native_scan v WHERE v.server_id=s.id AND v.credential_revision=s.credential_revision
                        AND v.seen>=now()-interval '90 seconds') AS migration_ready,
                    s.acknowledged_at,s.process_owner,s.process_status,s.desired_process,s.process_reported_at,
                    s.package_port,s.deploy_mode,s.deploy_port,s.deploy_revision,s.center_locked,
                    CASE WHEN @p1 THEN s.sync_group END AS sync_group,s.sync_enabled,
                    coalesce(s.process_owner='managed' AND s.desired_process='stopped' AND s.process_status='stopped'
                        AND s.process_reported_at>=now()-make_interval(secs=>@p3),false) AS confirmed_stopped,
                    CASE WHEN s.game_kind='classified' THEN l.seen ELSE s.acknowledged_at END AS plugin_seen,
                    coalesce(CASE WHEN s.game_kind='classified' THEN l.seen>=now()-interval '20 seconds'
                        ELSE s.acknowledged_at>=now()-make_interval(secs=>@p3) END,false) AS plugin_online,
                    coalesce(s.last_poll >= now() - make_interval(secs=>@p3),false) AS online
                FROM station_workspace_server w JOIN station_server s ON s.id=w.server_id
                LEFT JOIN station_live l ON l.server_id=s.id LEFT JOIN station_node_host n ON n.id=s.node_id WHERE w.workspace_id=@p0 AND station_operable(s.id) AND
                    (@p1 OR EXISTS(SELECT 1 FROM station_workspace_member m
                     JOIN station_effective_group_server g ON g.group_id=m.group_id
                     WHERE m.workspace_id=w.workspace_id AND m.email=@p2 AND g.server_id=s.id))
                ORDER BY plugin_online DESC, online DESC, s.name,s.id
                """,id,isOwner,account.Email,site.NodeOfflineSeconds)).ToArray();
            if(isOwner)
            {
                granted=Permissions;
                groups=(await Query(c,"""
                    SELECT g.id,g.name,g.priority,g.permissions,
                    ARRAY(SELECT server_id FROM station_effective_group_server e WHERE e.group_id=g.id AND station_operable(e.server_id) ORDER BY server_id) AS effective_servers,
                    ARRAY(SELECT sync_group FROM station_workspace_group_sync WHERE group_id=g.id ORDER BY sync_group) AS sync_groups,ARRAY(
                        SELECT server_id FROM station_workspace_group_server WHERE group_id=g.id AND station_operable(server_id) ORDER BY server_id
                    ) AS servers FROM station_workspace_group g WHERE workspace_id=@p0 ORDER BY name
                    """,id)).ToArray();
                members=(await Query(c,"""
                    SELECT m.email,m.group_id,g.name AS group_name,l.id IS NOT NULL AS registered,a.disabled_at IS NOT NULL AS disabled
                    FROM station_workspace_member m JOIN station_workspace_group g ON g.id=m.group_id
                    LEFT JOIN station_workspace_login l ON l.scope='00000000-0000-0000-0000-000000000000' AND l.email=m.email
                    LEFT JOIN station_account a ON a.id=l.id
                    WHERE m.workspace_id=@p0 ORDER BY m.email
                    """,id)).ToArray();
            }
            else
            {
                var membership=(await Query(c,"""
                    SELECT g.permissions FROM station_workspace_member m JOIN station_workspace_group g ON g.id=m.group_id
                    WHERE m.workspace_id=@p0 AND m.email=@p1
                    """,id,account.Email)).SingleOrDefault();
                granted=WorkspacePermissions.Expand(membership?["permissions"] as string[] ?? []);
            }
        }
        var owns=space!=null && Equals(space["owner_id"],account.Id);
        var workspace=space==null?null:new { id=space["id"], name=space["name"], code=owns?space["entry_code"]:null, owns };
        var choices=account.Role=="member"?(await WorkspaceAuth.MemberSpaces(c,account.Email)).Select(row=>new{id=row["id"],name=row["name"]}).ToArray():[];
        var duties=await Query(c,"""
            SELECT s.id,s.name,g.duty FROM station_ops_effective g JOIN station_server s ON s.id=g.server_id
            WHERE g.account_id=@p0 AND station_operable(s.id) ORDER BY s.name
            """,account.Id);
        return Results.Ok(new { account.Name,account.Platform,account.Reviewer,account.Role,workspace,choices,servers,groups,members,granted,duties,
            classifiedDownload=owns?ClassifiedVersion(h.RequestServices.GetRequiredService<IConfiguration>()):null,
            available=owns?Permissions:Array.Empty<string>() });
    }

    static string? ClassifiedVersion(IConfiguration settings)
    {
        var directory=settings["Workspace:DeploymentDirectory"];
        if(string.IsNullOrWhiteSpace(directory))return null;
        try{
            var version=System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(directory,"Station.Game.Classified.dll")).Version;
            return version!=null&&version!=new Version(0,0,0,0)?version.ToString(3):null;
        }catch(Exception error) when(error is IOException or BadImageFormatException or UnauthorizedAccessException){return null;}
    }

    static async Task<IResult> Create(HttpContext h,JsonElement body)
    {
        var a=Account(h);
        if(a.Role!="owner")throw new Problem(403,"仅服主可以创建管理范围");
        var name=Input.Text(body,"name",70).Trim();
        var c=Connection(h);
        await using var tx=await c.BeginTransactionAsync();
        var created=await Query(c,"""
            INSERT INTO station_workspace VALUES(@p0,@p1,@p2,@p3)
            ON CONFLICT(owner_id) DO NOTHING RETURNING id
            """,Guid.NewGuid(),a.Id,name,Convert.ToHexString(RandomNumberGenerator.GetBytes(6)));
        if(created.Count!=1)throw new Problem(409,"账号已经有管理范围");
        await WriteAudit(c,a,h,(Guid)created[0]["id"]!,"workspace.create",null,new{name});
        await tx.CommitAsync();
        return Results.Ok(new{created=true});
    }

    static async Task<IResult> Enroll(HttpContext h,JsonElement body)
    {
        var a=Account(h);
        var c=Connection(h);
        var workspace=a.Platform?Input.Id(body,"workspace"):await Owned(c,a);
        var server=Input.Id(body,"serverId");
        var name=Input.Text(body,"name",80).Trim();
        var game=Input.Text(body,"game",20);
        if(game is not ("scpsl" or "classified"))throw new Problem(400,"游戏类型无效");
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        if(a.Platform&&(await Query(c,"""
            SELECT 1 FROM station_workspace w JOIN station_account u ON u.id=w.owner_id
            JOIN station_workspace_login l ON l.id=u.id
            WHERE w.id=@p0 AND u.disabled_at IS NULL AND l.owner_enabled FOR UPDATE OF w
            """,workspace)).Count==0)throw new Problem(409,"目标空间不可用");
        if(name.Any(char.IsControl)||name.Length==0)throw new Problem(400,"服名需要填写一行文字");
        if((await Query(c,"""
            SELECT 1 FROM station_workspace_server ws JOIN station_server s ON s.id=ws.server_id
            WHERE ws.workspace_id=@p0 AND lower(s.name)=lower(@p1)
            """,workspace,name)).Count!=0)throw new Problem(409,"当前空间已有同名服务器");
        var rows=await Query(c,"""
            INSERT INTO station_server(id,name,game_kind) VALUES(@p0,@p1,@p2)
            ON CONFLICT(id) DO NOTHING RETURNING id
            """,server,name,game);
        if(rows.Count==0)throw new Problem(409,"该服务器 ID 已使用");
        var nodeToken=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await Query(c,"INSERT INTO station_workspace_server VALUES(@p0,@p1)",server,workspace);
        if(a.Platform){
            await Query(c,"UPDATE station_server SET desired_process='stopped',maintenance=true WHERE id=@p0",server);
            await Audit(c,server,a.Id.ToString(),"platform","fleet.create",server.ToString(),"",null,new{name,game,workspace},h.Connection.RemoteIpAddress?.ToString());
            await tx.CommitAsync();
            return Results.Json(new {serverId=server},statusCode:201);
        }
        await Query(c,"INSERT INTO station_node_credential(server_id,token_hash) VALUES(@p0,@p1)",server,Digest(nodeToken));
        await Audit(c,server,a.Id.ToString(),"workspace-owner","workspace.server.enroll",null,
            Input.AuditNote(body),null,new{name,game,workspace},h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Json(new {serverId=server,nodeToken},statusCode:201);
    }

    static async Task<IResult> Package(HttpContext h,JsonElement body,IConfiguration settings)
    {
        var a=Account(h);
        var c=Connection(h);
        var workspace=await Owned(c,a);
        var server=Input.Id(body,"serverId");
        var filesOnly=body.TryGetProperty("filesOnly",out var files)&&files.ValueKind==JsonValueKind.True;
        var reissue=body.TryGetProperty("reissue",out var issue)&&issue.ValueKind==JsonValueKind.True;
        long expected=0;
        if(reissue&&(filesOnly||!body.TryGetProperty("revision",out var revision)||revision.ValueKind!=JsonValueKind.Number||!revision.TryGetInt64(out expected)))
            throw new Problem(400,"请重新确认签发节点凭据");
        var token=filesOnly||reissue?"":Input.Text(body,"nodeToken",64);
        await using var tx=await c.BeginTransactionAsync();
        if(!filesOnly)await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var row=(await Query(c,"""
            SELECT s.game_kind,s.node_id,s.center_locked,s.deploy_revision,s.deploy_mode FROM station_workspace_server w JOIN station_server s ON s.id=w.server_id
            LEFT JOIN station_node_credential k ON k.server_id=s.id
            WHERE w.workspace_id=@p0 AND s.id=@p1 AND NOT s.center_locked AND (@p4 OR NOT s.ever_connected OR station_plugin_ok(s.id)) AND s.retired_at IS NULL AND (@p3 OR k.token_hash=@p2)
            """,workspace,server,Digest(token),filesOnly||reissue,filesOnly)).SingleOrDefault() ?? throw new Problem(403,"服务器归属或节点凭据不匹配");
        var directory=settings["Workspace:DeploymentDirectory"];
        var origin=settings["Workspace:PublicOrigin"];
        if(!Uri.TryCreate(origin,UriKind.Absolute,out var center)||center.Scheme!="https"||center.AbsolutePath!="/"||
            center.UserInfo.Length!=0||center.Query.Length!=0||center.Fragment.Length!=0)
            throw new Problem(503,"中心还没有配置有效的部署 HTTPS 地址");
        var game=(string)row["game_kind"]!;
        if(!filesOnly && body.TryGetProperty("deployRevision",out var rev) &&
           (rev.ValueKind!=JsonValueKind.Number||!rev.TryGetInt64(out var seen)||!Equals(row["deploy_revision"],seen)))
            throw new Problem(409,"部署方式已变化，请刷新后重新下载。");
        if(body.TryGetProperty("credentialsOnly",out var credentialsOnly)&&credentialsOnly.ValueKind==JsonValueKind.True){
            if(!reissue||a.Role!="owner"||!body.TryGetProperty("deployRevision",out _))
                throw new Problem(400,"请以服主身份确认部署方式和凭据版本");
            using var package=new MemoryStream();
            var issued=await WorkspaceLifecycle.ApplyCredential(h,server,"rotate",expected);
            using(var archive=new ZipArchive(package,ZipArchiveMode.Create,true)){
                if(game=="classified"&&Equals(row["deploy_mode"],"mcsm"))
                    AddText(archive,"Station/direct.txt",center.GetLeftPart(UriPartial.Authority)+"\n"+server+"\n"+issued.Token+"\n");
                else AddText(archive,game=="classified"?"Station/secrets/server.token":"secrets/server.token",issued.Token!);
            }
            var file=Results.File(package.ToArray(),"application/zip","Station-credential-"+server.ToString("N")+".zip");
            h.Response.Headers.CacheControl="no-store";
            await tx.CommitAsync();
            return file;
        }
        if(string.IsNullOrWhiteSpace(directory))throw new Problem(503,"中心还没有配置节点发布文件");
        var plugin=game=="classified"?"Station.Game.Classified.dll":"Station.Game.LabApi.dll";
        var node=Path.Combine(directory,"Station.Node.exe");
        var dll=Path.Combine(directory,plugin);
        if(!File.Exists(node)||!File.Exists(dll))throw new Problem(503,"节点发布文件不完整");
        // Keep the owner-only update identical to the verified offline distribution.
        var version=System.Reflection.AssemblyName.GetAssemblyName(node).Version;
        var release = (version?.ToString(),game=="classified" ? ClassifiedVersion(settings) : null) switch {
            ("5.18.0.0","0.9.7") => ("5.18","FEBE64833C0C3039E1B31795C1490076937DCEAB741C4736AE4C19178533A54D"),
            ("5.17.1.0","0.9.6") => ("5.17.1","7578D4596870625CBDA2306AE135A0B18A981EA418EC8C30B77799BC4E712898"),
            ("5.17.0.0","0.9.5") => ("5.17","21DAEEAC16A929A98BA44DE4F6C51DEBBB8DB98D804FA58EC80CC32DCEDC0621"),
            ("5.16.0.0","0.9.5") => ("5.16","E907754FA2C499B8FE0181FCB387DF80FC74AC51600F7100A5D4E2AE33F18D82"),
            _ => (null,null)
        };
        if(filesOnly && release.Item1!=null){
            var bundle=$"Station-1147-D.{release.Item1}-Classified-Update.zip";
            var bundlePath=Path.Combine(directory,bundle);
            if(!File.Exists(bundlePath))throw new Problem(503,"更新包缺失，请联系中心管理员");
            var payload=await File.ReadAllBytesAsync(bundlePath);
            var sha=Convert.ToHexString(SHA256.HashData(payload));
            if(sha!=release.Item2)
                throw new Problem(503,"更新包校验失败，请联系中心管理员");
            await Audit(c,server,a.Id.ToString(),"workspace-owner","node.files.download",server.ToString(),"",null,
                new{game,plugin,bundle,sha},h.Connection.RemoteIpAddress?.ToString());
            await tx.CommitAsync();
            return Results.File(payload,"application/zip",bundle);
        }
        using var bytes=new MemoryStream();
        using(var archive=new ZipArchive(bytes,ZipArchiveMode.Create,leaveOpen:true))
        {
            var integrated=game=="classified"&&!filesOnly;
            var direct=integrated&&body.TryGetProperty("instance",out var chosen)&&chosen.ValueKind==JsonValueKind.Object&&
                chosen.TryGetProperty("mode",out var choice)&&choice.ValueKind==JsonValueKind.String&&choice.GetString()=="mcsm";
            if(!direct)archive.CreateEntryFromFile(node,integrated?"Station/Station.Node.exe":"Station.Node.exe");
            archive.CreateEntryFromFile(dll,"Plugins/"+plugin);
            if(filesOnly){
                if(game=="classified")AddServiceTool(archive,"ServiceSetup.ps1");
                AddText(archive,"更新说明.txt","仅适用于已绑定的游戏服。先停止对应游戏实例和守护程序，备份旧版，再分别替换插件目录的 "+plugin+" 和节点目录的 Station.Node.exe。保留原配置和凭据。"+
                    (game=="classified"?"\r\n独立守护模式还需将 ServiceSetup.ps1 放入 Station 目录。已有服务按原方式启动。未注册服务时，在游戏根目录以管理员身份运行 PowerShell，执行 .\\Station\\ServiceSetup.ps1 -Automatic。\r\n需要代解析时，在 Station\\server.json 中设置 \"EnableGameDnsFallback\": true。仅插件模式只替换插件。":"再按原方式启动。"));
            }else if(game=="classified"){
                if(row["center_locked"] is true)throw new Problem(403,"中心锁定期间无法重新部署");
                var sample=WriteClassifiedPackage(archive,body,server,center.GetLeftPart(UriPartial.Authority));
                if(!sample){
                    var instance=body.GetProperty("instance");
                    var root=instance.TryGetProperty("gameRoot",out var given)&&given.ValueKind==JsonValueKind.String&&
                        !string.IsNullOrWhiteSpace(given.GetString())?given.GetString()!.Trim().TrimEnd('\\').ToUpperInvariant():null;
                    var port=instance.GetProperty("gamePort").GetInt32();
                    if(row["node_id"]!=null&&(await Query(c,"""
                        SELECT 1 FROM station_server WHERE node_id=@p0 AND id<>@p1 AND retired_at IS NULL
                        AND (package_root=@p2 OR package_port=@p3)
                        """,row["node_id"],server,root,port)).Count>0)
                        throw new Problem(409,"此主机上已有逻辑服使用相同游戏目录或端口");
                    await Query(c,"UPDATE station_server SET package_root=@p1,package_port=@p2 WHERE id=@p0",server,root,port);
                    await RecordDeployment(h,server,Input.Text(instance,"mode",12),port);
                }
                AddText(archive,"部署说明.txt",direct?
                    "MCSM 固定启动模式。停服后解压至游戏根目录，保留原启动项。只启动游戏即可。Station/direct.txt 含本服凭据，禁止外传。切换模式前先停用原节点，备份并移出旧 Station 目录。":
                    "安装器已启动 Windows 服务时无需手动启动。手动解压请双击启动节点.cmd。节点守护模式从网页启动游戏，云托管模式由原面板启动游戏。切换模式前先停用并注销旧服务，备份并移出旧 Station 目录。请保护 Station 内凭据。"+(sample?"请核对 Station/server.json 的端口。":""));
            }else{
                AddText(archive,"节点配置.json",JsonSerializer.Serialize(new{ServerId=server,Center=center.GetLeftPart(UriPartial.Authority)},new JsonSerializerOptions{WriteIndented=true}));
                AddText(archive,"部署说明.txt",$"""
                    此包包含本服节点凭据。将 DLL 部署到 SCP: Secret Laboratory 的 LabAPI 插件目录。
                    节点与游戏均设置 STATION_SERVER_ID={server}。节点另设 STATION_CENTER={center.GetLeftPart(UriPartial.Authority)}、
                    STATION_NODE_TOKEN（secrets/server.token 的内容）及 STATION_GAME_SID（游戏进程账号 SID）。
                    节点与游戏分别设置自己的 STATION_CERT 指纹及对端证书 STATION_PEER_SHA256。
                    证书配置参照整套发布包《安装与验证》的 LabAPI 节。在上述环境变量下运行 Station.Node.exe。
                    """);
            }
            if(reissue)token=(await WorkspaceLifecycle.ApplyCredential(h,server,"rotate",expected)).Token!;
            if(direct)AddText(archive,"Station/direct.txt",center.GetLeftPart(UriPartial.Authority)+"\n"+server+"\n"+token+"\n");
            else if(!filesOnly)AddText(archive,integrated?"Station/secrets/server.token":"secrets/server.token",token);
        }
        await Audit(c,server,a.Id.ToString(),"workspace-owner",filesOnly?"node.files.download":"node.package.download",
            server.ToString(),"",null,new{game,plugin,reissue},h.Connection.RemoteIpAddress?.ToString());
        var result=Results.File(bytes.ToArray(),"application/zip",(filesOnly?"Station-files-":"Station-node-")+server.ToString("N")+".zip");
        await tx.CommitAsync();
        h.Response.Headers.CacheControl="no-store";
        return result;
    }

    static async Task<IResult> RenameServer(HttpContext h,Guid server,JsonElement body)
    {
        var actor=Account(h);
        var c=Connection(h);
        var name=Input.Text(body,"name",80).Trim();
        if(name.Any(char.IsControl)||name.Length==0)throw new Problem(400,"服名需要填写一行文字");
        var expected=Input.Text(body,"previousName",80);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var before=(await Query(c,"""
            SELECT s.name,ws.workspace_id FROM station_server s JOIN station_workspace_server ws ON ws.server_id=s.id
            JOIN station_workspace w ON w.id=ws.workspace_id JOIN station_account a ON a.id=w.owner_id
            JOIN station_workspace_login l ON l.id=a.id
            WHERE s.id=@p0 AND station_operable(s.id) AND (@p3 OR (w.owner_id=@p1 AND @p2='owner' AND l.owner_enabled AND a.disabled_at IS NULL))
            FOR UPDATE OF s
            """,server,actor.Id,actor.Role,actor.Platform)).SingleOrDefault()??throw new Problem(403,"仅中心和所属服主可以修改逻辑服名称");
        if(!Equals(before["name"],expected))throw new Problem(409,"服名已变更，请刷新后重试");
        if(!Equals(name,expected)){
            if((await Query(c,"""
                SELECT 1 FROM station_workspace_server ws JOIN station_server s ON s.id=ws.server_id
                WHERE ws.workspace_id=@p0 AND lower(s.name)=lower(@p1) AND s.id<>@p2
                """,before["workspace_id"],name,server)).Count!=0)throw new Problem(409,"当前空间已有同名服务器");
            await Query(c,"UPDATE station_server SET name=@p1, process_revision=process_revision+1 WHERE id=@p0",server,name);
            await Audit(c,server,actor.Id.ToString(),actor.Platform?"platform":"workspace-owner","workspace.server.rename",server.ToString(),"",before,
                new{name},h.Connection.RemoteIpAddress?.ToString());
        }
        await tx.CommitAsync();
        return Results.Ok(new{name});
    }

    static bool WriteClassifiedPackage(ZipArchive archive,JsonElement body,Guid server,string center)
    {
        var sample=!body.TryGetProperty("instance",out var instance);
        if(!sample&&instance.ValueKind!=JsonValueKind.Object)throw new Problem(400,"部署配置格式不正确");
        var root=sample||!instance.TryGetProperty("gameRoot",out var supplied)?"":supplied.ValueKind==JsonValueKind.String?supplied.GetString()!.Trim():throw new Problem(400,"路径格式无效");
        if(root.Length>0&&(root.Length>200||!System.Text.RegularExpressions.Regex.IsMatch(root,@"\A[A-Za-z]:\\[^<>:""/|?*\p{Cc}]+\z")||
            root.Split('\\').Any(part=>part is "." or "..")))throw new Problem(400,"请提供有效的盘符路径或留空自动定位");
        int port=8888;
        if(!sample&&(!instance.TryGetProperty("gamePort",out var rawPort)||rawPort.ValueKind!=JsonValueKind.Number||
            !rawPort.TryGetInt32(out port)||port is <1 or >65535))throw new Problem(400,"端口必须为 1 到 65535 的整数");
        var mode=sample?"platform":Input.Text(instance,"mode",12);
        if(mode is not("platform" or "managed" or "mcsm"))throw new Problem(400,"请选择有效的守护方式");
        AddText(archive,"Station/mode.txt",mode);
        AddText(archive,"启动与目录说明.txt",DeploymentGuide(mode,port));
        if(mode=="mcsm")return false;
        bool signed=mode=="managed"&&PluginPolicy.Latest!=null;
        if(signed){
            using var output=archive.CreateEntry("Station/release.cer").Open();
            output.Write(PluginPolicy.Certificate);
        }
        AddText(archive,"Station/server.json",JsonSerializer.Serialize(new{
            ServerId=server,Center=center,GameRoot="..",GamePort=port,Mode=mode,ReleasePublicCert=signed?"release.cer":null,
            NodeTokenFile=@"secrets\server.token",CacheRoot="cache",
            GameArguments=mode=="managed"?"-batchmode -nographics":null,AllowForceStop=false,
            EnableGameDnsFallback=mode=="managed"
        },new JsonSerializerOptions{WriteIndented=true}));
        AddText(archive,"Station/host.json","[\"server.json\"]");
        AddText(archive,"启动节点.cmd","@echo off\r\nchcp 65001 >nul\r\ncd /d \"%~dp0Station\" || (echo 未找到 Station 文件夹，请解压完整部署包。 & pause & exit /b 1)\r\nif not exist server.json (echo 未找到本服配置，请检查完整部署包。 & pause & exit /b 1)\r\nif not exist Station.Node.exe (echo 未找到守护程序，请检查文件完整性。 & pause & exit /b 1)\r\n"+(mode=="managed"?
            "powershell.exe -NoProfile -Command \"try { $p=Start-Process -FilePath (Resolve-Path 'Station.Node.exe').Path -ArgumentList 'run-profile server.json' -WorkingDirectory (Get-Location).Path -Verb RunAs -PassThru -ErrorAction Stop; if ($p.WaitForExit(3000) -and $p.ExitCode -ne 0) {exit 2}; exit 0 } catch { exit 1 }\"\r\nif errorlevel 2 (echo 节点启动失败，请检查本服配置、凭据、游戏目录和已有守护进程。 & pause & exit /b 1)\r\nif not errorlevel 1 exit /b 0\r\necho 正在使用当前账号权限启动。\r\n":"")+
            "\"Station.Node.exe\" run-profile \"server.json\"\r\nif errorlevel 1 pause\r\n");
        if(mode=="managed")AddServiceTool(archive,"Station/ServiceSetup.ps1");
        return sample;
    }

    internal static void AddServiceTool(ZipArchive archive,string name)
    {
        using var stream=typeof(WorkspaceAdmin).Assembly.GetManifestResourceStream("Station.ServiceSetup")!;
        using var output=archive.CreateEntry(name).Open();
        stream.CopyTo(output);
    }

    internal static void AddText(ZipArchive archive,string name,string text)
    {
        using var writer=new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }

    static async Task<IResult> SetGroup(HttpContext h,JsonElement body)
    {
        var a=Account(h);
        var c=Connection(h);
        var workspace=await Owned(c,a);
        var action=Input.Text(body,"action",12);
        var id=action=="create"?Guid.NewGuid():Input.Id(body,"id");
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var prior=(await Query(c,"SELECT id,name,priority,permissions FROM station_workspace_group WHERE id=@p0 AND workspace_id=@p1",id,workspace)).SingleOrDefault();
        if(action!="create" && prior==null)throw new Problem(404,"权限组未找到");
        if(prior!=null&&(await Query(c,"SELECT 1 FROM station_workspace_group_server WHERE group_id=@p0 AND NOT station_operable(server_id) LIMIT 1",id)).Count>0)
            throw new Problem(409,"权限组包含受限逻辑服，暂时不能修改或删除");
        if(action=="delete")
        {
            if((await Query(c,"SELECT 1 FROM station_workspace_member WHERE group_id=@p0 LIMIT 1",id)).Count>0)
                throw new Problem(409,"请先将成员移到其他权限组");
            await Query(c,"DELETE FROM station_workspace_group_server WHERE group_id=@p0",id);
            await Query(c,"DELETE FROM station_workspace_group WHERE id=@p0",id);
            await WriteAudit(c,a,h,workspace,"workspace.group.delete",prior,null,id.ToString());
        }
        else
        {
            if(action is not ("create" or "update"))throw new Problem(400,"未知权限组操作");
            var name=Input.Text(body,"name",64).Trim();
            var permissions=JsonArray(body,"permissions",Permissions.Length);
            if(!permissions.All(WorkspacePermissions.IsKnown))throw new Problem(400,"包含未知权限");
            permissions=WorkspacePermissions.Expand(permissions);
            int priority=(int?)prior?["priority"]??20;
            if(body.TryGetProperty("priority",out var rank)&&(rank.ValueKind!=JsonValueKind.Number||!rank.TryGetInt32(out priority)||priority is <2 or >9999))
                throw new Problem(400,"管理组等级应为 2 至 9999，1 仅供服主使用");
            var serverText=JsonArray(body,"servers",100);
            if(serverText.Any(value=>!Guid.TryParse(value,out _)))throw new Problem(400,"服务器 ID 无效");
            var servers=serverText.Select(Guid.Parse).ToArray();
            var syncGroups=body.TryGetProperty("syncGroups",out _)
                ?JsonArray(body,"syncGroups",100).Select(x=>Guid.TryParse(x,out var key)?key:throw new Problem(400,"合作组 ID 无效")).Distinct().ToArray()
                :(await Query(c,"SELECT sync_group FROM station_workspace_group_sync WHERE group_id=@p0",id)).Select(x=>(Guid)x["sync_group"]!).ToArray();
            if(syncGroups.Length>0 && body.TryGetProperty("syncGroups",out _) && (await Query(c,"""
                SELECT DISTINCT s.sync_group FROM station_workspace_server w JOIN station_server s ON s.id=w.server_id
                WHERE w.workspace_id=@p0 AND station_operable(s.id) AND s.sync_group=ANY(@p1) AND s.retired_at IS NULL
                """,workspace,syncGroups)).Count!=syncGroups.Length)throw new Problem(403,"合作组中没有你名下的逻辑服，请刷新后再试");
            var allowed=await Query(c,"SELECT server_id FROM station_workspace_server WHERE workspace_id=@p0 AND server_id=ANY(@p1) AND station_operable(server_id)",workspace,servers);
            if(allowed.Count!=servers.Length)throw new Problem(403,"服务器超出该服主的管理范围");
            if((await Query(c,"SELECT id FROM station_workspace_group WHERE workspace_id=@p0 AND name=@p1 AND id<>@p2",workspace,name,id)).Count>0)
                throw new Problem(409,"权限组名称已存在");
            await Query(c,"""
                INSERT INTO station_workspace_group(id,workspace_id,name,permissions,priority) VALUES(@p0,@p1,@p2,@p3,@p4)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name,permissions=excluded.permissions,priority=excluded.priority
                """,id,workspace,name,permissions,priority);
            await Query(c,"DELETE FROM station_workspace_group_server WHERE group_id=@p0",id);
            await Query(c,"INSERT INTO station_workspace_group_server SELECT @p0,@p1,unnest(@p2::uuid[])",workspace,id,servers);
            await Query(c,"DELETE FROM station_workspace_group_sync WHERE group_id=@p0",id);
            await Query(c,"INSERT INTO station_workspace_group_sync SELECT @p0,@p1,unnest(@p2::uuid[])",workspace,id,syncGroups);
            await Query(c,"""
                UPDATE station_identity_member m SET binding_revoked=true,revision=revision+1
                FROM station_server s WHERE m.server_id=s.id AND m.bound_group=@p0 AND NOT m.binding_revoked
                  AND NOT (m.server_id=ANY(@p1)) AND NOT coalesce(s.sync_group=ANY(@p2),false)
                  AND NOT EXISTS(SELECT FROM station_effective_group_server x WHERE x.group_id=@p0 AND x.server_id=m.server_id)
                """,id,servers,syncGroups);
            await WriteAudit(c,a,h,workspace,"workspace.group."+action,prior,new{id,name,priority,permissions,servers,syncGroups},id.ToString());
        }
        await tx.CommitAsync();
        return Results.Ok(new{id});
    }

    static async Task<IResult> SetMember(HttpContext h,JsonElement body)
    {
        var a=Account(h);
        var c=Connection(h);
        var workspace=a.Platform?Input.Id(body,"workspace"):await Owned(c,a);
        var email=WorkspaceAuth.Email(Input.Text(body,"email",254));
        var action=Input.Text(body,"action",12);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var prior=(await Query(c,"SELECT group_id FROM station_workspace_member WHERE workspace_id=@p0 AND email=@p1",workspace,email)).SingleOrDefault();
        if(a.Platform && (action!="assign"||prior!=null))throw new Problem(409,"已有成员请由服主调整权限。");
        if(action=="revoke")
        {
            await Query(c,"DELETE FROM station_workspace_member WHERE workspace_id=@p0 AND email=@p1",workspace,email);
            await Query(c,"DELETE FROM station_workspace_session s USING station_workspace_login l WHERE s.account_id=l.id AND s.context_id=@p0 AND s.role='member' AND l.email=@p1",workspace,email);
            await WriteAudit(c,a,h,workspace,"workspace.member.revoke",prior,null,email);
        }
        else if(action=="assign")
        {
            var group=Input.Id(body,"group");
            if((await Query(c,"SELECT id FROM station_workspace_group WHERE workspace_id=@p0 AND id=@p1",workspace,group)).Count==0)
                throw new Problem(404,"权限组未找到");
            await Query(c,"""
                INSERT INTO station_workspace_member(workspace_id,email,group_id) VALUES(@p0,@p1,@p2)
                ON CONFLICT(workspace_id,email) DO UPDATE SET group_id=excluded.group_id
                """,workspace,email,group);
            await WriteAudit(c,a,h,workspace,a.Platform?"platform.member.add":"workspace.member.assign",prior,new{group},email);
        }
        else throw new Problem(400,"未知成员操作");
        await tx.CommitAsync();
        return Results.Ok(new{changed=true});
    }

    public static async Task<Dictionary<string,object?>?> ServerAccess(NpgsqlConnection c,WorkspacePrincipal a,Guid server,string resource,bool write)
    {
        if((await Query(c,"SELECT 1 WHERE station_operable(@p0)",server)).Count==0)return null;
        if(!write&&resource=="player-history"&&a.Role=="owner")
            return (await Query(c,"""
                SELECT 'owner' AS role,s.translate,s.game_kind FROM station_server s
                JOIN station_workspace_history ws ON ws.server_id=s.id JOIN station_workspace w ON w.id=ws.workspace_id
                WHERE s.id=@p0 AND w.owner_id=@p1
                """,server,a.Id)).SingleOrDefault();
        var owned=(await Query(c,"""
            SELECT 'owner' AS role,s.translate,s.game_kind FROM station_server s
            JOIN station_workspace_server ws ON ws.server_id=s.id JOIN station_workspace w ON w.id=ws.workspace_id
            WHERE s.id=@p0 AND w.owner_id=@p1 AND @p2='owner'
            """,server,a.Id,a.Role)).SingleOrDefault();
        if(owned!=null)
        {
            // Team management for this login lives in workspace groups, with server-scoped grants.
            return resource=="members"?null:owned;
        }
        var required=WorkspacePermissions.For(resource,write);
        if(required.Length==0 || a.Role!="member" || a.Scope==Guid.Empty)return null;
        var match=(await Query(c,"""
            SELECT 'manager' AS role,s.translate,s.game_kind,g.permissions FROM station_workspace_member m
            JOIN station_workspace_group g ON g.workspace_id=m.workspace_id AND g.id=m.group_id
            JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=g.workspace_id
            JOIN station_server s ON s.id=gs.server_id
            WHERE m.workspace_id=@p0 AND m.email=@p1 AND s.id=@p2
            """,a.Scope,a.Email,server)).SingleOrDefault();
        if(match?["permissions"] is not string[] granted)return null;
        var effective=WorkspacePermissions.Expand(granted);
        if(!required.Intersect(effective).Any())return null;
        match["permissions"]=effective;
        return match;
    }

    static NpgsqlConnection Connection(HttpContext h)=>(NpgsqlConnection)h.Items["connection"]!;
    static WorkspacePrincipal Account(HttpContext h)=>(WorkspacePrincipal)h.Items["workspace"]!;
    static async Task<Dictionary<string,object?>?> FindSpace(NpgsqlConnection c,WorkspacePrincipal a)=>
        (await Query(c,"SELECT id,owner_id,name,entry_code FROM station_workspace WHERE (@p2='owner' AND owner_id=@p0) OR (@p2='member' AND id=@p1)",
            a.Id,a.Scope,a.Role)).SingleOrDefault();

    static async Task<Guid> Owned(NpgsqlConnection c,WorkspacePrincipal a)
    {
        var row=await FindSpace(c,a);
        if(a.Role!="owner" || !Equals(row?["owner_id"],a.Id))throw new Problem(403,"仅服主可以执行此操作");
        return (Guid)row!["id"]!;
    }

    static string[] JsonArray(JsonElement body,string name,int limit)
    {
        if(!body.TryGetProperty(name,out var array)||array.ValueKind!=JsonValueKind.Array||array.GetArrayLength()>limit)
            throw new Problem(400,"无效列表 "+name);
        return array.EnumerateArray().Select(value=>value.ValueKind==JsonValueKind.String?value.GetString()!:
            throw new Problem(400,"无效列表项 "+name)).Distinct(StringComparer.Ordinal).ToArray();
    }

    static Task WriteAudit(NpgsqlConnection c,WorkspacePrincipal a,HttpContext h,Guid workspace,string action,object? before,object? after,string? target=null)=>
        Query(c,"""
            INSERT INTO station_audit(actor,role,operation,target,reason,before_data,after_data,ip,workspace_id)
            VALUES(@p0,@p7,@p1,@p2,'',@p3::jsonb,@p4::jsonb,@p5::inet,@p6)
            """,a.Id.ToString(),action,target ?? workspace.ToString(),JsonSerializer.Serialize(before),
            JsonSerializer.Serialize(after),h.Connection.RemoteIpAddress?.ToString(),workspace,a.Platform?"platform":"workspace-owner");
}
