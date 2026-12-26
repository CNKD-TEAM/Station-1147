// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;
using static Store;

static partial class WorkspaceAdmin
{
    static readonly MemoryCache SetupRequests=new(new MemoryCacheOptions{SizeLimit=2048});
    sealed record SetupRequest(WorkspacePrincipal Owner,Guid Server,string Mode,int Port,long Revision,long Credential);
    static string DeploymentGuide(string mode,int port)
    {
        var guide=mode switch {
            "mcsm"=>"仅插件直连。保留原面板的游戏启动项，启动 SCP Classified Site.exe 即可。没有独立守护程序、启动脚本或守护更新。Station\\direct.txt 是本服连接配置。",
            "platform"=>"云面板启动。先双击根目录的「启动节点.cmd」，再用原面板启动游戏。游戏进程和插件文件更新由面板管理。",
            _=>"独立服务器守护。新版 EXE 安装器自动注册并启动本服的 Windows 服务，优先使用本地系统账户，不适用时回退到本服专用账户。请在游戏服面板单独设置「开机恢复」。手动解压或服务未启动时可双击「启动节点.cmd」，请勿重复运行。"
        };
        return "站点 1147 · 启动与目录说明\r\n登记的游戏服 UDP 端口 "+port+"，请核对游戏根目录 config.ini 中的 port。安装器不会改写游戏配置，守护程序主动连接中心，无需另设监听端口。\r\n"+guide+
            "\r\n\r\n根目录与 SCP Classified Site.exe 位于同一目录。\r\nPlugins\\Station.Game.Classified.dll 由游戏加载。\r\nStation\\mode.txt 记录当前安装方式。"+
            (mode=="mcsm"?"":"\r\nStation\\Station.Node.exe 为守护程序，请用启动节点.cmd 加载 Station\\server.json，勿单独运行。\r\nStation\\secrets 存放私密凭据，Station\\cache 为运行缓存，StationBridge 用于游戏和节点通信。"+
            (mode=="managed"?"\r\n在游戏根目录用管理员 PowerShell 运行 .\\Station\\ServiceSetup.ps1 -Automatic 可注册本服的专用服务。切换模式或移除前先停服，使用 -Remove 注销。已注册时不要重复创建。\r\nStation\\server.json 中 EnableGameDnsFallback 控制游戏 DNS 代解析。仅在检测到解析失败时添加 hosts 记录，中心每 30 分钟复查，变更随策略下发。服务账号需要 hosts 写权限才能写入。关闭后如需恢复系统 DNS，请手动移除带 # Station-Classified 标记的对应行，注意同机共享。":""))+
            "\r\n不要外传 Station 目录。安装后在后台「接入与下载」查看节点与插件心跳。\r\n";
    }
    static async Task<Dictionary<string,object?>> DeploymentRow(HttpContext h,Guid server,JsonElement body)
    {
        var c=Connection(h);
        var space=await Owned(c,Account(h));
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var row=(await Query(c,"""
            SELECT s.deploy_mode,s.deploy_port,s.deploy_revision,s.credential_revision,s.center_locked,s.node_id,s.game_kind
            FROM station_server s JOIN station_workspace_server w ON s.id=w.server_id
            WHERE s.id=@p0 AND w.workspace_id=@p1 AND (NOT s.ever_connected OR station_plugin_ok(s.id)) AND s.retired_at IS NULL FOR UPDATE OF s
            """,server,space)).SingleOrDefault()??throw new Problem(403,"没有此逻辑服的部署权限。");
        if(row["game_kind"] is not "classified")throw new Problem(400,"此功能仅适用于机密站点。");
        if(row["center_locked"] is true)throw new Problem(403,"此服已被中心锁定。");
        if(!body.TryGetProperty("deployRevision",out var r)||r.ValueKind!=JsonValueKind.Number||
           !r.TryGetInt64(out var version)||!Equals(row["deploy_revision"],version))throw new Problem(409,"部署设置已变化，请刷新后重试。");
        return row;
    }
    static async Task<long> RecordDeployment(HttpContext h,Guid server,string mode,int port)
    {
        var c=Connection(h);
        var before=(await Query(c,"SELECT deploy_mode,deploy_port,deploy_revision FROM station_server WHERE id=@p0 FOR UPDATE",server)).Single();
        if(Equals(before["deploy_mode"],mode)&&Equals(before["deploy_port"],port))return (long)before["deploy_revision"]!;
        var after=(await Query(c,"""
            UPDATE station_server SET deploy_mode=@p1,deploy_port=@p2,deploy_revision=deploy_revision+1
            WHERE id=@p0 RETURNING deploy_mode,deploy_port,deploy_revision
            """,server,mode,port)).Single();
        await Audit(c,server,Account(h).Id.ToString(),"owner","node.deployment.change",server.ToString(),"",before,after,h.Connection.RemoteIpAddress?.ToString());
        return (long)after["deploy_revision"]!;
    }
    static async Task<IResult> SaveDeployment(HttpContext h,Guid server,JsonElement body)
    {
        var c=Connection(h);
        await using var tx=await c.BeginTransactionAsync();
        var row=await DeploymentRow(h,server,body);
        var mode=Input.Text(body,"mode",12);
        if(mode is not ("managed" or "platform" or "mcsm")||!body.TryGetProperty("gamePort",out var raw)||
           raw.ValueKind!=JsonValueKind.Number||!raw.TryGetInt32(out var port)||port is <1 or >65535)
            throw new Problem(400,"请选择部署方式，端口应在 1 到 65535 之间。");
        if(row["node_id"]!=null&&(await Query(c,"""
            SELECT 1 FROM station_server WHERE node_id=@p0 AND id<>@p1 AND retired_at IS NULL
            AND (package_port=@p2 OR deploy_port=@p2)
            """,row["node_id"],server,port)).Count!=0)throw new Problem(409,"同一主机上的其他逻辑服已使用该端口。");
        var revision=await RecordDeployment(h,server,mode,port);
        await tx.CommitAsync();
        return Results.Ok(new{revision});
    }
    static async Task<IResult> Installer(HttpContext h,Guid server,JsonElement body,IConfiguration settings)
    {
        var c=Connection(h);
        await using var tx=await c.BeginTransactionAsync();
        var row=await DeploymentRow(h,server,body);
        if(row["deploy_mode"] is not string mode||row["deploy_port"] is not int port)throw new Problem(400,"请先保存部署方式。");
        if(!string.Equals(settings["Workspace:PublicOrigin"]?.TrimEnd('/'),"https://station.example.org",StringComparison.OrdinalIgnoreCase))
            throw new Problem(503,"安装器与中心地址不匹配。");
        var file=Path.Combine(AppContext.BaseDirectory,"Station.Setup.exe");
        if(!File.Exists(file))throw new Problem(503,"安装器尚未发布，请使用完整压缩包。");
        var ticket=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var request=new SetupRequest(Account(h),server,mode,port,(long)row["deploy_revision"]!,(long)row["credential_revision"]!);
        var bytes=await File.ReadAllBytesAsync(file);
        var trailer=Encoding.ASCII.GetBytes("ST1147:"+server.ToString("N")+mode.PadRight(8)+ticket);
        await Audit(c,server,request.Owner.Id.ToString(),"owner","node.installer.download",server.ToString(),"",null,new{mode,port},h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        SetupRequests.Set(Digest(ticket),request,new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromMinutes(30)));
        return Results.File(bytes.Concat(trailer).ToArray(),"application/octet-stream","Station-Setup-"+server.ToString("N")+".exe");
    }
    static async Task<IResult> ExchangeInstaller(HttpContext h,NpgsqlDataSource db,IConfiguration settings)
    {
        h.Response.Headers.CacheControl="no-store";
        if(!h.Request.IsHttps)return Results.BadRequest();
        var key=h.Request.Headers["X-Station-Setup"].ToString();
        if(key.Length!=64||!SetupRequests.TryGetValue(Digest(key),out SetupRequest? req)||req==null)return Results.StatusCode(410);
        await using var c=await db.OpenConnectionAsync();
        h.Items["connection"]=c;
        h.Items["workspace"]=req.Owner;
        try{
            // The package transaction rechecks owner, lock, retirement and both revisions.
            // The first successful exchange rotates the credential, invalidating all sibling tickets.
            var body=JsonSerializer.SerializeToElement(new{serverId=req.Server,reissue=true,revision=req.Credential,
                deployRevision=req.Revision,instance=new{mode=req.Mode,gamePort=req.Port}});
            var result=await Package(h,body,settings);
            SetupRequests.Remove(Digest(key));
            return result;
        }catch(Problem p){return Results.Json(new{error=p.Message},statusCode:p.Status);}
    }
}
