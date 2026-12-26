// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.HttpOverrides;
using static Store;

if(args is ["workspace-smtp-check"]){
    var probe=WebApplication.CreateBuilder(Array.Empty<string>());
    try{
        await WorkspaceMail.Check(probe.Configuration,probe.Environment);
        Console.WriteLine("SMTP connection and authentication check passed.");
    }catch(Exception error) when(error is Problem || WorkspaceMail.IsTransportFailure(error)){
        Console.Error.WriteLine("SMTP check failed ("+error.GetType().Name+").");
        Environment.ExitCode=1;
    }
    return;
}

var db = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("STATION_DB")
    ?? throw new InvalidOperationException("请设置 STATION_DB 数据库连接字符串"));
if(args.FirstOrDefault() is "audit-snapshot" or "audit-verify" or "audit-restore"){
    await AuditArchive.Run(db,args);
    return;
}
if(args.FirstOrDefault() is "migrate" or "provision" or "node-key" or "reviewer" or "platform-admin" or "workspace-admin" or "workspace-import" or "workspace-recovery")
{
    await using var c=await db.OpenConnectionAsync();
    if(args[0]=="migrate")
    {
        await using var cmd=new NpgsqlCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"schema.sql")),c);
        await cmd.ExecuteNonQueryAsync();
        return;
    }
    if(args[0]=="workspace-admin"){
        if(args.Length!=2)throw new ArgumentException("workspace-admin <已验证的平台邮箱>");
        await WorkspaceAdmin.GrantPlatform(c,args[1]);
        return;
    }
    if(args[0]=="workspace-recovery"){
        if(args.Length!=2)throw new ArgumentException("workspace-recovery <管理账号邮箱>");
        Console.WriteLine(await WorkspaceRecovery.Issue(c,args[1]));
        return;
    }
    if(args[0]=="workspace-import"){
        if(args.Length!=3||!Guid.TryParse(args[2],out var existing))
            throw new ArgumentException("workspace-import <辅助所有者的平台邮箱> <已有 ServerId>");
        await WorkspaceAdmin.ImportServer(c,args[1],existing);
        return;
    }
    if(args[0] is "reviewer" or "platform-admin"){
        if(args.Length!=2)throw new ArgumentException(args[0]+" <中心账号名称>");
        bool isPlatformAdmin=args[0]=="platform-admin";
        var reviewer=Guid.NewGuid();var keyValue=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using var transaction=await c.BeginTransactionAsync();
        await Query(c,"INSERT INTO station_account(id,name,token_hash) VALUES(@p0,@p1,@p2)",reviewer,args[1],Digest(keyValue));
        await Query(c,"INSERT INTO station_reviewer VALUES(@p0)",reviewer);
        if(isPlatformAdmin)await Query(c,"INSERT INTO station_platform_admin VALUES(@p0)",reviewer);
        await Query(c,"INSERT INTO station_audit(actor,role,operation,target,reason) VALUES('local-provision','operator',@p0,@p1,'本机初始化中心账号')",
            isPlatformAdmin?"platform.grant":"reviewer.grant",reviewer.ToString());
        await transaction.CommitAsync();Console.WriteLine(keyValue);return;
    }
    if(args[0]=="node-key"){
        if(args.Length!=2||!Guid.TryParse(args[1],out var sid))throw new ArgumentException("node-key <ServerId>");
        var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using var transaction=await c.BeginTransactionAsync();
        await Query(c,"INSERT INTO station_node_credential VALUES(@p0,@p1) ON CONFLICT(server_id) DO UPDATE SET token_hash=excluded.token_hash",sid,Digest(token));
        await Audit(c,sid,"local-provision","operator","node.credential.rotate",null,"签发节点读取凭据",null,null,null);
        await transaction.CommitAsync();Console.WriteLine(token);return;
    }
    if(args.Length is not (5 or 6) || !Guid.TryParse(args[1],out var serverId) || args[4] is not ("owner" or "manager"))
        throw new ArgumentException("provision <ServerId> <服务器名> <账号显示名> <owner|manager> [scpsl|classified]");
    string game = args.Length == 6 ? args[5] : "scpsl";
    if(game is not ("scpsl" or "classified"))throw new ArgumentException("未知游戏类型");
    var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    var account=Guid.NewGuid();
    await using var tx=await c.BeginTransactionAsync();
    await Query(c,"INSERT INTO station_server(id,name,game_kind) VALUES(@p0,@p1,@p2) ON CONFLICT(id) DO NOTHING",serverId,args[2],game);
    if(!Equals((await Query(c,"SELECT game_kind FROM station_server WHERE id=@p0",serverId)).Single()["game_kind"],game))throw new ArgumentException("该逻辑服的游戏类型与请求不一致");
    await Query(c,"INSERT INTO station_account(id,name,token_hash) VALUES(@p0,@p1,@p2)",account,args[3],Digest(key));
    await Query(c,"INSERT INTO station_access VALUES(@p0,@p1,@p2)",account,serverId,args[4]);
    await Audit(c,serverId,"local-provision","operator","grant",account.ToString(),"本机初始化账号",null,new{role=args[4]},null);
    await tx.CommitAsync();
    Console.WriteLine(key);
    return;
}
var builder=WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(db);
var panelKeys=builder.Configuration["Station:PanelKeys"];
if(!string.IsNullOrWhiteSpace(panelKeys))
    builder.Services.AddDataProtection().SetApplicationName("StationCenter").PersistKeysToFileSystem(new DirectoryInfo(panelKeys));
builder.Services.AddSingleton<GameDns>();
builder.Services.AddHostedService(sp=>sp.GetRequiredService<GameDns>());
builder.Services.AddHostedService<AuditArchive>();
builder.Services.AddHostedService<InstanceDesk.StartupChecks>();
builder.Services.AddHostedService<InstanceDesk.PanelUpdates>();
builder.Services.AddSingleton<QwenTranslation>();
builder.Services.AddHttpClient("translator",c=>{
    c.Timeout=TimeSpan.FromSeconds(10);
    c.MaxResponseContentBufferSize=64*1024;
})
    .ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false});
builder.Services.AddHttpClient<WorkspaceCaptcha>(client=>{
    client.Timeout=TimeSpan.FromSeconds(7);
    client.MaxResponseContentBufferSize=16_384;
}).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false});
builder.Services.AddHostedService<TranslationWorker>();builder.Services.AddHostedService<EvidenceTimeouts>();
WorkspaceAuth.Configure(builder.Services);
builder.WebHost.ConfigureKestrel(k=>k.Limits.MaxRequestBodySize=3*1024*1024);
var app=builder.Build();
PluginPolicy.Load(app.Configuration);
NodeUpdates.Load(app.Configuration);
app.UseForwardedHeaders(new ForwardedHeadersOptions { ForwardedHeaders=ForwardedHeaders.XForwardedFor|ForwardedHeaders.XForwardedProto });
app.Use(async (ctx,next)=>{
    ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
    ctx.Response.Headers["Referrer-Policy"]="same-origin";
    ctx.Response.Headers["Content-Security-Policy"]="frame-ancestors 'self'; object-src 'none'; base-uri 'self'";
    if(ctx.Request.Path.StartsWithSegments("/station-chat.zip") || ctx.Request.Path.StartsWithSegments("/api/player") || ctx.Request.Path=="/player.html" || ctx.Request.Path=="/player.js"){
        ctx.Response.StatusCode=404;return;
    }
    if((HttpMethods.IsGet(ctx.Request.Method)||HttpMethods.IsHead(ctx.Request.Method)) &&
        ctx.Request.Path=="/"&&!ctx.Request.Query.ContainsKey("scope")){
        ctx.Response.Redirect("/workspace.html");return;
    }
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions {
    OnPrepareResponse = file => {
        // Entry pages select the versioned bundles. Always check the current release.
        if (file.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            file.Context.Response.Headers.CacheControl = "no-store, max-age=0";
    }
});
// Serve only the two published desktop and Android clients. Node bundles contain per-server credentials.
foreach(var (name,mime) in new[]{
    ("Station-1147-D.6.3-Windows.exe","application/octet-stream"),
    ("Station-1147-D.6.3-Android.apk","application/vnd.android.package-archive")
}){
    var path=Path.Combine(AppContext.BaseDirectory,"client-files",name);
    foreach(var previous in new[]{"D.5.13","D.6.0","D.6.1","D.6.2"})
        app.MapMethods("/downloads/"+name.Replace("D.6.3",previous),["GET","HEAD"],()=>Results.Redirect("/downloads/"+name));
    app.MapMethods("/downloads/"+name,["GET","HEAD"],(HttpContext context)=>{
        if(!File.Exists(path))return Results.NotFound();
        context.Response.Headers["X-Content-Type-Options"]="nosniff";
        context.Response.Headers.CacheControl="public,max-age=3600";
        return Results.File(path,mime,name,enableRangeProcessing:true);
    });
}
app.UseRateLimiter();
app.Use(async (ctx,next)=>{
    await next();
    if(ctx.Response.StatusCode==403 && ctx.Items["workspace"] is WorkspacePrincipal actor)
        await AuditAccess.Denied(db,ctx,actor);
});
WorkspaceAuth.Map(app);
WorkspaceAdmin.Map(app);
app.Use(async (ctx,next)=>{
    if(!ctx.Request.Path.StartsWithSegments("/api")){await next();return;}
    ctx.Response.Headers.CacheControl="no-store";
    var auth=ctx.Request.Headers.Authorization.ToString();
    if(!WorkspaceAuth.IsClient(ctx) && (!auth.StartsWith("Bearer ",StringComparison.Ordinal)||auth.Length!=71)){
        ctx.Response.StatusCode=401;return;
    }
    await using var c=await db.OpenConnectionAsync();
    if(WorkspaceAuth.IsClient(ctx)){
        var principal=await WorkspaceAuth.ResolveSession(c,ctx);
        if(principal==null){ctx.Response.StatusCode=401;return;}
        ctx.Items["workspace"]=principal;
        if(!WorkspaceAuth.AllowsLegacyPath(ctx,principal)){ctx.Response.StatusCode=403;return;}
        ctx.Items["account"]=principal.Id;
        ctx.Items["connection"]=c;
        try{await next();}catch(Problem p){ctx.Response.StatusCode=p.Status;await ctx.Response.WriteAsJsonAsync(new{error=p.Message});}
        return;
    }
    var account=(await Query(c,"SELECT id FROM station_account WHERE token_hash=@p0 AND disabled_at IS NULL",Digest(auth[7..]))).SingleOrDefault();
    if(account==null){ctx.Response.StatusCode=401;return;}
    ctx.Items["account"]=account["id"];ctx.Items["connection"]=c;
    try{await next();}catch(Problem p){ctx.Response.StatusCode=p.Status;await ctx.Response.WriteAsJsonAsync(new{error=p.Message});}
});
// Classified refreshes its identity lease every ten seconds. A late receipt from
// the previous lease must never confirm the new policy or apply its reports.
using var recentPolicies=new MemoryCache(new MemoryCacheOptions{SizeLimit=16384});
var gameNames=app.Services.GetRequiredService<GameDns>();
app.MapGet("/node/{id:guid}/game-dns/{name}",async(HttpContext h,Guid id,string name)=>{
    h.Response.Headers.CacheControl="no-store";
    var auth=h.Request.Headers.Authorization.ToString();
    if(auth.Length!=71||!auth.StartsWith("Bearer ",StringComparison.Ordinal))return Results.Unauthorized();
    if(!Station.Local.GameHosts.Allowed(name))return Results.BadRequest();
    await using(var c=await db.OpenConnectionAsync()){
        if((await Query(c,"""
            SELECT 1 FROM station_node_credential n JOIN station_server s ON s.id=n.server_id
            WHERE n.server_id=@p0 AND n.token_hash=@p1 AND s.game_kind='classified'
                AND s.process_owner='managed' AND NOT s.center_locked AND s.retired_at IS NULL
            """,id,Digest(auth[7..]))).Count==0)return Results.Unauthorized();
    }
    return Results.Ok(new{name,addresses=gameNames.Addresses(name)});
});
app.MapGet("/node/{id:guid}/policy",async(HttpContext h,Guid id)=>{
    h.Response.Headers.CacheControl="no-store";
    var auth=h.Request.Headers.Authorization.ToString();
    if(auth.Length!=71||!auth.StartsWith("Bearer ",StringComparison.Ordinal))return Results.Unauthorized();
    await using var c=await db.OpenConnectionAsync();
    await using var tx=await c.BeginTransactionAsync();
    var server=(await Query(c,"""
        SELECT game_kind,center_locked,retired_at FROM station_server WHERE id=@p0 FOR UPDATE
        """,id)).SingleOrDefault();
    if(server==null||(await Query(c,"SELECT 1 FROM station_node_credential WHERE server_id=@p0 AND token_hash=@p1",
        id,Digest(auth[7..]))).Count==0)return Results.Unauthorized();
    var gameKind=server["game_kind"];
    var reported=h.Request.Headers["X-Station-Node-Version"].ToString();
    var nodeVersion=reported.Length<=32&&Version.TryParse(reported,out var v)&&v.Build>=0&&v.Revision<0
        ?v.ToString(3):null;
    bool capable=Equals(gameKind,"classified")&&nodeVersion!=null&&h.Request.Headers["X-Station-Node-Updater"]=="1"&&
        h.Request.Headers["X-Station-Process-Owner"]=="managed";
    await Query(c,"UPDATE station_server SET last_poll=now(),node_version=@p1::text,node_updater=@p2 WHERE id=@p0",id,nodeVersion,capable);
    await ProcessRoutes.RecordOwnership(c,id,h.Request.Headers["X-Station-Process-Owner"].ToString());
    if(capable||h.Request.Headers.ContainsKey("X-Station-Node-Download")){
        var package=await NodeUpdates.Poll(c,id,h,nodeVersion,capable);
        if(package!=null){await tx.CommitAsync();return package;}
    }
    if(Equals(gameKind,"classified")&&server["center_locked"] is false&&server["retired_at"]==null&&
       h.Request.Headers["X-Station-Process-Owner"].ToString()=="managed")
        gameNames.SendChanges(h);
    var config=(await Query(c,"SELECT * FROM station_governance_config WHERE singleton")).Single();
    var appeal=LiveManagement.PublicAppeal((string)config["appeal_group"]!);
    var rows=await Query(c,"""
        SELECT id,player,original,english,expires,proposal_id,custom_message FROM station_penalty
        WHERE ((server_id=@p0 AND ban_group_id IS NULL) OR
               (ban_group_id IN (SELECT group_id FROM station_ban_group_server WHERE server_id=@p0)) OR
               (proposal_id IS NOT NULL AND server_id IN (SELECT id FROM station_server WHERE game_kind=@p1)))
              AND kind='ban' AND revoked IS NULL AND (expires IS NULL OR expires>now())
        ORDER BY (proposal_id IS NOT NULL) DESC,(ban_group_id IS NOT NULL) DESC,at DESC,id
        """,id,gameKind);
    var text=new System.Text.StringBuilder("station-policy-v1\n");
    foreach(var row in rows){
        string reason=(string)row["original"]!+(row["english"] is string en?"\n【机器自动翻译，仅供参考】\n"+en:"");
        long expiry=row["expires"] is DateTime dt?new DateTimeOffset(dt).ToUnixTimeSeconds():0;
        static string Encode(string s)=>Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s));
        if(row["proposal_id"]!=null){
            string template=(string)(row["custom_message"]??config[expiry==0?"permanent":"temporary"])!;
            string contacts=appeal.Length>0?appeal:"请联系站点中心申请复核，服主无权解除全局封禁";
            bool included=false;
            reason=System.Text.RegularExpressions.Regex.Replace(template,@"\{\{(Reason|ExpireTime|AppealGroup)\}\}",m=>{
                if(m.Groups[1].Value=="Reason")return reason;
                if(m.Groups[1].Value=="ExpireTime")return expiry==0?"永久":((DateTime)row["expires"]!).ToString("yyyy-MM-dd HH:mm 'UTC'");
                if(included)return "";
                included=true;
                return contacts;
            });
            if(!included)reason+="\n申诉联系："+contacts;
        }else if(Equals(gameKind,"classified")){
            reason+="\nExpires: "+(expiry==0?"Never":((DateTime)row["expires"]!).ToString("yyyy-MM-dd HH:mm 'UTC'"));
            if(appeal.Length>0)reason+="\nAppeal: "+appeal;
        }
        text.Append(Encode((string)row["player"]!)).Append('\t').Append(expiry).Append('\t').Append(Encode(reason)).Append('\t').Append(row["id"]).Append('\n');
    }
    var pending=(await Query(c,"SELECT id,player,created FROM station_proposal WHERE server_id=@p0 AND log_status='pending' AND created>now()-interval '2 minutes' ORDER BY created LIMIT 1",id)).SingleOrDefault();
    if(pending!=null){text.Append("Q\t").Append(pending["id"]).Append('\t').Append(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes((string)pending["player"]!))).Append('\t').Append(new DateTimeOffset((DateTime)pending["created"]!).ToUnixTimeSeconds()).Append('\n');}
    string? identityHash=null;
    if(Equals(gameKind,"classified")){
        await LiveManagement.Append(c,id,text,appeal);
        identityHash=await IdentityTitles.Append(c,id,text);
    }
    string payload=text.ToString();
    await Query(c,"UPDATE station_server SET policy_digest=@p1,issued_bans=@p2,identity_issued_hash=@p3,refresh_attempts=refresh_attempts+CASE WHEN refresh_requested IS NOT NULL AND refresh_confirmed IS NULL THEN 1 ELSE 0 END WHERE id=@p0",id,Digest(payload),rows.Select(r=>(Guid)r["id"]!).ToArray(),identityHash);
    await tx.CommitAsync();
    var issuedDigest=Digest(payload);
    recentPolicies.Set((id,Digest(auth[7..]),issuedDigest),true,
        new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromSeconds(30)));
    h.Response.Headers["X-Station-Digest"]=issuedDigest;
    return Results.Text(payload,"text/plain; charset=utf-8");
});
app.MapPost("/node/{id:guid}/ack",async(HttpContext h,Guid id,JsonElement b)=>{
    var auth=h.Request.Headers.Authorization.ToString();
    if(auth.Length!=71||!auth.StartsWith("Bearer ",StringComparison.Ordinal))return Results.Unauthorized();
    if(b.ValueKind!=JsonValueKind.Object||!b.TryGetProperty("boot",out var boot)||!boot.TryGetGuid(out var bootId)||bootId==Guid.Empty||
       !b.TryGetProperty("digest",out var digest)||digest.ValueKind!=JsonValueKind.String||digest.GetString()?.Length!=64||
       b.TryGetProperty("telemetry",out var live)&&live.ValueKind!=JsonValueKind.String||
       b.TryGetProperty("snapshot",out var snapshot)&&snapshot.ValueKind!=JsonValueKind.String)return Results.BadRequest();
    await using var c=await db.OpenConnectionAsync();
    await using var tx=await c.BeginTransactionAsync();
    // All effects of this acknowledgment roll back if any supplied report is rejected.
    var updated=await Query(c,"UPDATE station_server s SET acknowledged_at=now(),acknowledged_boot=@p2,identity_applied_hash=identity_issued_hash,applied_bans=issued_bans FROM station_node_credential n WHERE n.server_id=s.id AND s.id=@p0 AND n.token_hash=@p1 AND s.policy_digest=@p3 RETURNING s.id",id,Digest(auth[7..]),bootId,digest.GetString());
    if(updated.Count==0){
        var nodeHash=Digest(auth[7..]);
        if(recentPolicies.TryGetValue((id,nodeHash,digest.GetString()!),out _) &&
           (await Query(c,"SELECT 1 FROM station_node_credential WHERE server_id=@p0 AND token_hash=@p1",id,nodeHash)).Count==1){
            h.Response.Headers["X-Station-Policy"]="superseded";
            return Results.Accepted(value:new{confirmed=false,refresh=true});
        }
        return Results.StatusCode(403);
    }
    var refreshed=(await Query(c,"""
        UPDATE station_server SET refresh_confirmed=now() WHERE id=@p0 AND refresh_requested IS NOT NULL
          AND refresh_confirmed IS NULL AND refresh_attempts>0 RETURNING refresh_requested,refresh_confirmed,refresh_attempts
        """,id)).SingleOrDefault();
    if(refreshed!=null)await Audit(c,id,"node:"+id,"node","fleet.sync.confirmed",id.ToString(),"",null,refreshed,null);
    if(live.ValueKind==JsonValueKind.String&&live.GetString() is { Length:>0 } telemetry){
        try{
            if(!await LiveManagement.Accept(c,id,bootId,telemetry))return Results.NoContent();
        }catch(Problem e){return Results.BadRequest(new{error=e.Message});}
    }
    if(snapshot.ValueKind==JsonValueKind.String&&snapshot.GetString() is { Length:>0 } report){
        if(report.Length>12000)return Results.BadRequest();
        var lines=report.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        if(lines.Length is <2 or >102||!Guid.TryParse(lines[0],out var proposalId)||lines[1] is not("partial" or "complete"))return Results.BadRequest();
        var pending=(await Query(c,"SELECT created,player FROM station_proposal WHERE id=@p0 AND server_id=@p1 AND log_status='pending'",proposalId,id)).SingleOrDefault();
        if(pending!=null){long end=new DateTimeOffset((DateTime)pending["created"]!).ToUnixTimeSeconds();var events=new List<object>();
            foreach(var line in lines.Skip(2)){var f=line.Split(' ');if(f.Length!=2||!long.TryParse(f[0],out var at)||at>end||at<end-7200||f[1] is not("join" or "leave" or "death" or "kill"))return Results.BadRequest();events.Add(new{at,kind=f[1]});}
            string status=lines[1]=="partial"?"partial":events.Count==0?"empty":"success";
            var changed=await Query(c,"UPDATE station_proposal SET log_status=@p1,game_log=@p2::jsonb WHERE id=@p0 AND log_status='pending' RETURNING id",proposalId,status,JsonSerializer.Serialize(events));
            if(changed.Count==1)await Audit(c,id,"node:"+id,"node","proposal.logs",(string)pending["player"]!,"限时窗口玩家事件",null,new{proposalId,status,count=events.Count},h.Connection.RemoteIpAddress?.ToString());
        }
    }
    await tx.CommitAsync();
    return Results.NoContent();
});
ReviewRoutes.Map(app);
PlatformRoutes.Map(app);
AppealRoutes.Map(app);
Announcements.Map(app);
EventIngest.Map(app,db);
IdentityTitles.Map(app,db);
WorkspaceAdmin.MapNativeUpload(app,db);
ProcessRoutes.Map(app, db);
InstanceDesk.Map(app,db);
ReleaseRoutes.Map(app, db);
app.MapGet("/api/servers",async(HttpContext h,CancellationToken _)=> Results.Ok(await Query((NpgsqlConnection)h.Items["connection"]!,
    "SELECT s.id,s.name,s.game_kind,s.translate,s.auto_actions,s.sync_enabled,s.sync_group,s.last_poll,s.acknowledged_at,s.desired_process,s.process_status,s.process_reported_at,s.process_owner,a.role FROM station_server s JOIN station_access a ON a.server_id=s.id WHERE a.account_id=@p0 AND station_operable(s.id) ORDER BY name",h.Items["account"])));
app.MapMethods("/api/servers/{id:guid}/{resource}",new[]{"GET","POST"},async(HttpContext h,Guid id,string resource)=>{
    var c=(NpgsqlConnection)h.Items["connection"]!;var actor=(Guid)h.Items["account"]!;
    var write=h.Request.Method=="POST";
    // Read large uploads before taking the shared mutation lock. Check access again inside the transaction.
    JsonElement? upload=null;
    if(write&&resource=="proposals"){
        if(h.Items["workspace"] is WorkspacePrincipal client){
            if(await WorkspaceAdmin.ServerAccess(c,client,id,resource,true)==null)throw new Problem(403,"无此逻辑服权限");
        }else if((await Query(c,"SELECT 1 FROM station_access WHERE server_id=@p0 AND account_id=@p1",id,actor)).Count==0)
            throw new Problem(403,"无此逻辑服权限");
        GlobalBans.AllowEvidenceBody(h);
        try{upload=await JsonSerializer.DeserializeAsync<JsonElement>(h.Request.Body);}
        catch(JsonException){throw new Problem(400,"无效 JSON");}
    }
    await using var tx=await c.BeginTransactionAsync();
    if(write)await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
    var access=(h.Items["workspace"] is WorkspacePrincipal principal
        ? await WorkspaceAdmin.ServerAccess(c,principal,id,resource,write)
        : (await Query(c,"SELECT a.role,s.translate,s.game_kind FROM station_access a JOIN station_server s ON s.id=a.server_id WHERE s.id=@p0 AND a.account_id=@p1 AND station_operable(s.id) "+(write?"FOR UPDATE OF s,a":""),id,actor)).SingleOrDefault())
        ??throw new Problem(403,"无此逻辑服权限");
    var role=(string)access["role"]!;
    var game=(string)access["game_kind"]!;
    if(write&&(await Query(c,"SELECT id FROM station_server WHERE id=@p0 AND retired_at IS NOT NULL",id)).Count>0)
        throw new Problem(409,"逻辑服已移至回收站");
    if(!write)
    {
        if(resource=="ban-scope"){
            var branches=await WorkspaceAdmin.BranchBanNames(c,id);
            if(branches.Length>0)return Results.Ok(new{scope=(object?)null,branches,branchStamp=await WorkspaceAdmin.BranchStamp(c,id)});
            var scope=await CooperativeBans.Preview(c,h.Items["workspace"] as WorkspacePrincipal,id);
            return Results.Ok(new{scope});
        }
        if(resource=="identity"){var records=await IdentityTitles.Read(c,id,role,(string)access["game_kind"]!,h.Items["workspace"] is WorkspacePrincipal {Role:"owner"} owner?owner.Id:null);await tx.CommitAsync();return Results.Ok(records);}
        if(resource=="members"){var list=await Membership.Read(c,id,role);await tx.CommitAsync();return Results.Ok(list);}
        if(resource=="events"){var events=await LogQueries.Game(c,id,game,h.Request.Query);await tx.CommitAsync();return Results.Ok(events);}
        if(resource=="audit"){var logs=await LogQueries.AuditRows(c,id,h.Request.Query);await tx.CommitAsync();return Results.Ok(logs);}
        if(resource=="audit-export"){var file=await LogQueries.Export(c,id,actor,role,h);await tx.CommitAsync();return file;}
        if(resource=="player-history")return Results.Ok(await PlayerHistory.Local(c,id,game,h.Request.Query["player"].ToString()));
        if(resource=="live"){var live=await LiveManagement.Read(c,id);await tx.CommitAsync();return Results.Ok(live);}
        if(resource=="proposals"){var mine=await Query(c,"SELECT p.id,p.source_ban,p.player,p.description,p.status,p.review_comment,p.created,n.nickname,b.id AS final_ban_id FROM station_proposal p LEFT JOIN station_player_name n ON n.server_id=p.server_id AND n.player=p.player LEFT JOIN station_penalty b ON b.proposal_id=p.id WHERE p.server_id=@p0 AND p.submitter=@p1 ORDER BY p.created DESC",id,actor);await tx.CommitAsync();return Results.Ok(mine);}
        string sql=resource switch{
            "announcements"=>"SELECT * FROM station_announcement WHERE server_id=@p0 ORDER BY created DESC LIMIT 100",
            "rollout"=>"SELECT r.action,r.revision,r.status,r.reported_at,r.delivered_at,u.manifest FROM station_rollout r JOIN station_release u ON u.id=r.release_id WHERE r.server_id=@p0",
            "process"=>"SELECT desired_process,process_status,process_owner,process_reported_at,last_poll,acknowledged_at,node_id FROM station_server WHERE id=@p0",
            "moderation-config"=>"SELECT translate,auto_actions,sync_enabled,sync_group FROM station_server WHERE id=@p0",
            "rules"=>"SELECT * FROM station_rule WHERE server_id=@p0 AND NOT deleted ORDER BY threshold",
            "dispositions"=>"SELECT r.*,p.player,CASE WHEN r.state='queued' AND c.deadline<=now() THEN CASE WHEN c.sent IS NULL THEN 'expired' ELSE 'unknown' END ELSE r.state END AS current_state FROM station_disposition r JOIN station_visible_penalty p ON p.id=r.warning_id LEFT JOIN station_live_command c ON c.disposition_id=r.id WHERE r.server_id=@p0 ORDER BY r.created_at DESC LIMIT 200",
            "invites"=>"SELECT id,group_id,source,destination,created_at,CASE WHEN status='pending' AND created_at<=now()-interval '7 days' THEN 'expired' ELSE status END AS status FROM station_invite WHERE (destination=@p0 OR source=@p0) AND station_operable(source) AND station_operable(destination) ORDER BY created_at DESC LIMIT 100",
            "sync-state"=>"""
                SELECT b.id,b.name,b.sync_enabled,b.last_poll,
                    (SELECT count(*) FROM station_rule r WHERE r.server_id=b.id AND NOT r.deleted) AS rules,
                    (SELECT count(*) FROM station_template t WHERE t.server_id=b.id AND NOT t.deleted) AS templates
                FROM station_server a JOIN station_server b ON a.sync_group=b.sync_group WHERE a.id=@p0 AND station_operable(b.id) ORDER BY b.name,b.id
                """,
            "proposal-candidates"=>"SELECT id,player,at FROM station_penalty WHERE server_id=@p0 AND kind='ban' AND revoked IS NULL AND proposal_id IS NULL AND ban_group_id IS NULL AND (expires IS NULL OR expires>now()) ORDER BY at DESC LIMIT 200",
            "warnings"=>$"""
                SELECT p.id,p.server_id AS source,s.name AS server_name,p.player,p.original,p.english,p.translation_status,
                    p.at,p.expires,p.revoked,d.counted,a.name AS actor_name,
                    CASE WHEN p.server_id=@p0 THEN {PlayerHistory.Revoker} END AS revoker_name,
                    d.counted AND p.revoked IS NULL AND (p.expires IS NULL OR p.expires>now()) AS active
                FROM station_warning_delivery d JOIN station_visible_penalty p ON p.id=d.warning_id
                JOIN station_server s ON s.id=p.server_id
                LEFT JOIN station_account a ON p.server_id=@p0 AND a.id=p.actor
                WHERE d.server_id=@p0
                """,
            "templates"=>"SELECT * FROM station_template WHERE server_id=@p0 AND NOT deleted ORDER BY tag,body",
            "durations"=>"SELECT duration_presets FROM station_server WHERE id=@p0",
            "penalties"=>$"""
                SELECT p.id,p.player,p.kind,p.original,p.english,p.translation_status,p.template_id,p.template_version,
                    p.at,p.expires,p.revoked,p.coop_batch,p.coop_group,p.branch_batch,p.branch_id,p.native_batch IS NOT NULL AS imported,d.counted,
                    {PlayerHistory.Revoker} AS revoker_name,
                    (r.id IS NOT NULL) AS automatic,CASE WHEN r.id IS NULL THEN a.name END AS actor_name
                FROM station_visible_penalty p JOIN station_account a ON a.id=p.actor
                LEFT JOIN station_warning_delivery d ON d.warning_id=p.id AND d.server_id=p.server_id
                LEFT JOIN station_disposition r ON r.id=p.request_id AND r.penalty_id=p.id AND r.server_id=p.server_id
                WHERE p.server_id=@p0 AND p.proposal_id IS NULL AND p.ban_group_id IS NULL
                """,
            _=>throw new Problem(404,"未知接口")};
        if(resource is "penalties" or "warnings"){
            var page=await PlayerHistory.Browse(c,id,sql,resource=="warnings",h.Request.Query,role,access.GetValueOrDefault("permissions") as string[]);
            await tx.CommitAsync();return page;
        }
        if(resource is "proposal-candidates" or "dispositions")
            sql="SELECT r.*,n.nickname FROM ("+sql+") r LEFT JOIN station_player_name n ON n.player=r.player AND n.server_id=@p0 ORDER BY r."+
                (resource=="dispositions"?"created_at":"at")+" DESC";
        var rows=await Query(c,sql,id);
        await tx.CommitAsync();return Results.Ok(rows);
    }
    JsonElement b;
    try{b=upload??await JsonSerializer.DeserializeAsync<JsonElement>(h.Request.Body);}catch(JsonException){throw new Problem(400,"无效 JSON");}
    if(b.ValueKind!=JsonValueKind.Object)throw new Problem(400,"需要 JSON 对象");
    var ip=h.Connection.RemoteIpAddress?.ToString();
    async Task Log(string op,string? target,string reason,object? before,object? after)=>
        await Audit(c,id,actor.ToString(),role,op,target,reason,before,after,ip);
    object result;
    if (resource is "live" or "penalties" or "revoke" && b.TryGetProperty("expectedActor",out _) && Input.Id(b,"expectedActor")!=actor)
        throw new Problem(409,"登录身份已改变，请刷新名单");
    switch(resource)
    {
        case "announcements":
            if(role!="owner")throw new Problem(403,"仅服主可以发布本服公告");
            result=await Announcements.Change(c,actor,id,b,ip);break;
        case "identity":result=await IdentityTitles.Write(c,id,actor,role,(string)access["game_kind"]!,b,ip);break;
        case "members":result=await Membership.Change(c,id,actor,role,b,ip);break;
        case "live":
            var kindOfCommand=Input.Text(b,"kind",16);
            WorkspacePermissions.Require(access,kindOfCommand=="teleport_point"?"live.teleport":"live."+kindOfCommand);
            result=await LiveManagement.Submit(c,id,actor,role,(string)access["game_kind"]!,b,ip,WorkspacePermissions.CanOverride(access));break;
        case "release":result=await ReleaseRoutes.Publish(c,id,actor,role,(string)access["game_kind"]!,b,ip);break;
        case "rollout":result=await ReleaseRoutes.Control(c,id,actor,role,b,ip);break;
        case "rollback":result=await ReleaseRoutes.Rollback(c,id,actor,role,b,ip);break;
        case "process":result=await ProcessRoutes.Set(c,id,actor,role,b,ip);break;
        case "proposals":result=await GlobalBans.Submit(c,id,actor,role,b,ip);break;
        case "rules":result=await WarningRules.Configure(c,id,actor.ToString(),role,b,ip);break;
        case "automation":
            if(role!="owner")throw new Problem(403,"仅服主可设置整服自动处置");
            if(!b.TryGetProperty("enabled",out var flag)||flag.ValueKind is not(JsonValueKind.True or JsonValueKind.False))throw new Problem(400,"需要 enabled");
            var prev=(await Query(c,"SELECT auto_actions FROM station_server WHERE id=@p0",id)).Single();
            await Query(c,"UPDATE station_server SET auto_actions=@p0 WHERE id=@p1",flag.GetBoolean(),id);
            await Log("automation.setting",null,Input.AuditNote(b),prev,flag.GetBoolean());result=new{enabled=flag.GetBoolean()};break;
        case "reset":
            if(role!="owner")throw new Problem(403,"仅服主可清空计数");
            var target=PlayerIdentity.ForGame(Input.Text(b,"player",128),game);
            var cleared=await Query(c,"UPDATE station_warning_delivery d SET counted=false FROM station_visible_penalty p WHERE p.id=d.warning_id AND d.server_id=@p0 AND p.player=@p1 AND d.counted RETURNING warning_id",id,target);
            await Log("warning.reset",target,Input.AuditNote(b),cleared,new{cleared=cleared.Count});result=new{cleared=cleared.Count};break;
        case "cooperation": result=await Cooperation.Change(c,id,actor.ToString(),role,b,ip);break;
        case "durations":{
            if(role!="owner")throw new Problem(403,"仅服主可以设置本服常用时长");
            if(!b.TryGetProperty("presets",out var presets)||presets.ValueKind!=JsonValueKind.Array||presets.GetArrayLength()>24)
                throw new Problem(400,"最多设置 24 个常用时长");
            var values=new List<string>();
            foreach(var item in presets.EnumerateArray()){
                var value=item.ValueKind==JsonValueKind.String?item.GetString()!.Trim().ToLowerInvariant():"";
                PenaltyTime.Parse(value);
                if(!values.Contains(value))values.Add(value);
            }
            var before=(await Query(c,"SELECT duration_presets FROM station_server WHERE id=@p0 FOR UPDATE",id)).Single();
            await Query(c,"UPDATE station_server SET duration_presets=@p1 WHERE id=@p0 OR id IN (SELECT dest FROM station_branch_peers WHERE source=@p0 AND station_operable(dest) AND 'templates'=ANY(features))",id,values.ToArray());
            await Log("duration.presets",null,"",before,new{duration_presets=values});result=new{presets=values};break;
        }
        case "translation":
            if(role!="owner")throw new Problem(403,"仅服主可切换翻译");
            if(!b.TryGetProperty("enabled",out var en)||en.ValueKind is not(JsonValueKind.True or JsonValueKind.False))throw new Problem(400,"需要 enabled");
            await Query(c,"UPDATE station_server SET translate=@p0 WHERE id=@p1",en.GetBoolean(),id);
            await Log("translation.setting",null,Input.AuditNote(b),access["translate"],en.GetBoolean());
            result=new{enabled=en.GetBoolean()};break;
        case "templates":
        {
            var action=Input.Text(b,"action");
            var template=action=="create"?Guid.NewGuid():Input.Id(b,"templateId");
            var old=(await Query(c,"SELECT * FROM station_template WHERE id=@p0 AND server_id=@p1 AND NOT deleted",template,id)).SingleOrDefault();
            if(action!="create" && old==null)throw new Problem(404,"模板不存在");
            if(old!=null && (!b.TryGetProperty("version",out var v)||v.ValueKind!=JsonValueKind.Number||!v.TryGetInt32(out var ver)||ver!=(int)old["version"]!))throw new Problem(409,"模板已更新，请重新读取");
            if(action=="delete")await Query(c,"UPDATE station_template SET deleted=true,version=version+1,changed_at=statement_timestamp() WHERE id=@p0",template);
            else if(action is "create" or "edit"){
                string body=Input.Text(b,"body"),kind=Input.Kind(b,true),tag=Input.Text(b,"tag",64,false);
                int? Seconds(string name,string column){
                    if(!b.TryGetProperty(name,out var field))return old?[column] as int?;
                    if(field.ValueKind==JsonValueKind.Null)return null;
                    if(field.ValueKind==JsonValueKind.Number&&field.TryGetInt32(out var minutes)&&minutes>0)return minutes;
                    throw new Problem(400,"建议时长应为正整数秒");
                }
                var min=Seconds("minSeconds","min_seconds");
                var max=Seconds("maxSeconds","max_seconds");
                if(min.HasValue!=max.HasValue||min>max)throw new Problem(400,"请填写完整的建议范围，最短时长不能大于最长时长");
                if(action=="create")await Query(c,"INSERT INTO station_template(id,server_id,version,body,tag,kind,family,min_seconds,max_seconds) VALUES(@p0,@p1,1,@p2,@p3,@p4,@p0,@p5,@p6)",template,id,body,tag,kind,min,max);
                else await Query(c,"UPDATE station_template SET version=version+1,body=@p1,tag=@p2,kind=@p3,min_seconds=@p4,max_seconds=@p5,changed_at=statement_timestamp() WHERE id=@p0",template,body,tag,kind,min,max);
            }else throw new Problem(400,"未知模板操作");
            var updated=(await Query(c,"SELECT * FROM station_template WHERE id=@p0",template)).Single();
            await Log("template."+action,template.ToString(),Input.AuditNote(b),old,updated);await Cooperation.CopyTemplate(c,id,updated,actor.ToString(),role,ip);result=updated;break;
        }
        case "penalties":
        {
            var request=Input.Id(b,"requestId");
            var kind=Input.Kind(b,false);var original=Input.Text(b,"original");
            WorkspacePermissions.Require(access,kind+".issue");
            var player=PlayerIdentity.ForGame(Input.Text(b,"player",128),game);
            bool canOverride=WorkspacePermissions.CanOverride(access);
            await WorkspacePermissions.CheckTarget(c,id,actor,role,player,canOverride);
            Guid? template=b.TryGetProperty("templateId",out var tid)&&tid.ValueKind!=JsonValueKind.Null?Input.Id(b,"templateId"):null;
            int? version=null;
            if(template!=null){if(!b.TryGetProperty("templateVersion",out var tv)||tv.ValueKind!=JsonValueKind.Number||!tv.TryGetInt32(out var n))throw new Problem(400,"缺少模板版本");version=n;}
            DateTime? expires=null;
            if(b.TryGetProperty("expires",out var exp)&&exp.ValueKind!=JsonValueKind.Null){
                if(exp.ValueKind!=JsonValueKind.String||!exp.TryGetDateTimeOffset(out var dt))throw new Problem(400,"到期时间无效");expires=dt.UtcDateTime;
            }
            var prior=(await Query(c,"SELECT * FROM station_penalty WHERE server_id=@p0 AND actor=@p1 AND request_id=@p2",id,actor,request)).SingleOrDefault();
            DateTime? issuedAt=null;
            if(b.TryGetProperty("duration",out var duration)){
                if(b.TryGetProperty("expires",out _)||duration.ValueKind!=JsonValueKind.String)throw new Problem(400,"请只填写一个有效时长");
                var seconds=PenaltyTime.Parse(duration.GetString()!);
                issuedAt=prior == null ? DateTime.UtcNow : (DateTime)prior["at"]!;
                expires=seconds.HasValue?issuedAt.Value.AddSeconds(seconds.Value):null;
            }
            if(prior!=null){
                await CooperativeBans.CheckRetry(c,prior,b);
                if(!Equals(prior["player"],player)||!Equals(prior["kind"],kind)||!Equals(prior["original"],original)||!Equals(prior["template_id"],template)||!Equals(prior["template_version"],version)||!Equals(prior["expires"],expires))throw new Problem(409,"请求编号已用于另一操作");
                result=new{id=prior["id"]};break;
            }
            if(expires.HasValue && expires<=DateTime.UtcNow)throw new Problem(400,"到期时间必须晚于当前时间");
            if(kind=="ban")await WorkspaceAdmin.VerifyBranchScope(c,id,b);
            bool protectedTarget=false;
            if(game=="classified"||b.TryGetProperty("session",out _) || b.TryGetProperty("boot",out _))
                protectedTarget=await LiveManagement.CheckSession(c,id,b,player,canOverride);
            if(template!=null && (await Query(c,"SELECT id FROM station_template WHERE id=@p0 AND server_id=@p1 AND version=@p2 AND NOT deleted AND kind IN ('both',@p3)",template,id,version,kind)).Count==0)
                throw new Problem(409,"模板版本、归属或用途不匹配");
            var penalty=Guid.NewGuid();string status=(bool)access["translate"]!?"pending":"off";
            await Query(c,"INSERT INTO station_penalty(id,server_id,actor,request_id,player,kind,original,template_id,template_version,expires,translation_status,at) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,coalesce(@p11::timestamptz,now()))",penalty,id,actor,request,player,kind,original,template,version,expires,status,issuedAt);
            if(b.TryGetProperty("cooperation",out var scope)){
                if(kind!="ban")throw new Problem(400,"合作组封禁仅适用于封禁");
                if((await WorkspaceAdmin.BranchBanNames(c,id)).Length>0)throw new Problem(409,"已开启分服封禁，请刷新后按分服范围操作");
                await CooperativeBans.Apply(c,h.Items["workspace"] as WorkspacePrincipal,id,actor,penalty,scope,player,original,ip,false);
            }
            else if(kind=="ban")await WorkspaceAdmin.BranchBan(c,h.Items["workspace"] as WorkspacePrincipal,id,actor,penalty,player,original,ip,false);
            if(kind=="warning")await Query(c,"INSERT INTO station_warning_delivery(warning_id,server_id) SELECT @p0,b.id FROM station_server a JOIN station_server b ON b.id=a.id OR (a.sync_enabled AND b.sync_enabled AND b.sync_group=a.sync_group) WHERE a.id=@p1 AND station_operable(b.id) UNION SELECT @p0,dest FROM station_branch_peers WHERE source=@p1 AND station_operable(dest) AND 'warnings'=ANY(features)",penalty,id);
            if(kind=="warning"){
                await WarningRules.Evaluate(c,penalty,player);
                if(Equals(access["game_kind"],"classified"))await LiveManagement.QueueWarning(c,id,actor,role,penalty,player,original,ip);
            }
            await Log(kind+".create",player,original,null,new{penalty,original,template,version,expires,status,nativeOverride=protectedTarget,
                batch=b.TryGetProperty("cooperation",out _)?(Guid?)penalty:null});result=new{id=penalty};break;
        }
        case "revoke":
        {
            var penalty=Input.Id(b,"penaltyId");var reason=Input.AuditNote(b);
            var prior=(await Query(c,"SELECT * FROM station_penalty WHERE id=@p0 AND server_id=@p1 AND proposal_id IS NULL AND ban_group_id IS NULL",penalty,id)).SingleOrDefault()??throw new Problem(404,"记录不存在");
            WorkspacePermissions.Require(access,prior["kind"]+".revoke");
            await WorkspacePermissions.CheckTarget(c,id,actor,role,(string)prior["player"]!,WorkspacePermissions.CanOverride(access));
            if(b.TryGetProperty("player",out _) && !Equals(prior["player"],PlayerIdentity.ForGame(Input.Text(b,"player",128),game)))
                throw new Problem(409,"当前玩家与处罚记录不符");
            if(b.TryGetProperty("cooperation",out var scope)){
                if(prior["coop_batch"]==null)throw new Problem(409,"此记录不是合作组封禁");
                await CooperativeBans.Apply(c,h.Items["workspace"] as WorkspacePrincipal,id,actor,penalty,scope,(string)prior["player"]!,reason,ip,true);
            }
            if(prior["revoked"]==null){
                if(prior["branch_batch"]!=null)
                    await WorkspaceAdmin.BranchBan(c,h.Items["workspace"] as WorkspacePrincipal,id,actor,penalty,(string)prior["player"]!,reason,ip,true);
                var after=(await Query(c,"UPDATE station_penalty SET revoked=now() WHERE id=@p0 RETURNING revoked",penalty)).Single();
                await Log(prior["kind"]+".revoke",(string)prior["player"]!,reason,prior,new{penalty,after,
                    batch=b.TryGetProperty("cooperation",out _)?prior["coop_batch"]:null});
            }
            result=new{id=penalty};break;
        }
        default:throw new Problem(404,"未知接口");
    }
    await tx.CommitAsync();return Results.Ok(result);
});
await app.RunAsync();

sealed class Problem(int status,string message):Exception(message){public int Status=>status;}
static class Input
{
    public static string AuditNote(JsonElement body,int max=1000)=>Text(body,"reason",max,false).Trim();
    public static string Text(JsonElement b,string key,int max=1000,bool required=true){
        var text=b.TryGetProperty(key,out var p)&&p.ValueKind==JsonValueKind.String?p.GetString():"";
        if((required&&string.IsNullOrWhiteSpace(text))||text!.Length>max)throw new Problem(400,"字段无效 "+key);
        return text;
    }
    public static Guid Id(JsonElement b,string key)=>Guid.TryParse(Text(b,key,40),out var id)?id:throw new Problem(400,"标识无效 "+key);
    public static string Kind(JsonElement b,bool both){var kind=Text(b,"kind");
        return kind is "warning" or "ban" || both&&kind=="both"?kind:throw new Problem(400,"处罚范围无效");}
}























