// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using static Store;

using Microsoft.AspNetCore.DataProtection;
using System.Net;
using System.Net.Sockets;
static partial class InstanceDesk
{
    record Binding(Uri Address,string Daemon,string Instance,string Key,bool Public=false);
    // Check the actual socket destination on each new connection, including after DNS changes.
    static readonly HttpClient External=new(new SocketsHttpHandler {
        UseProxy=false,AllowAutoRedirect=false,UseCookies=false,PooledConnectionLifetime=TimeSpan.FromMinutes(2),
        ConnectCallback=async (context,ct)=>{
            var host=context.DnsEndPoint;
            foreach(var ip in await Dns.GetHostAddressesAsync(host.Host,AddressFamily.InterNetwork,ct)){
                var b=ip.GetAddressBytes();
                if(b[0] is 0 or 10 or 127 or >=224 || b[0]==100 && b[1] is >=64 and <=127 ||
                   b[0]==169 && b[1]==254 || b[0]==172 && b[1] is >=16 and <=31 ||
                   b[0]==192 && b[1] is 0 or 168 || b[0]==198 && b[1] is 18 or 19)continue;
                var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
                try{await socket.ConnectAsync(ip,host.Port,ct);return new NetworkStream(socket,true);}
                catch{socket.Dispose();throw;}
            }
            throw new HttpRequestException("No public endpoint");
        }
    }){Timeout=TimeSpan.FromSeconds(6),MaxResponseContentBufferSize=1024*1024};
    static Binding ParseBinding(JsonElement body,bool discover=false)
    {
        var address=Input.Text(body,"address",256).Trim();
        var daemon=discover?"":Input.Text(body,"daemon",32).ToLowerInvariant();
        var instance=discover?"":Input.Text(body,"instance",32).ToLowerInvariant();
        var key=Input.Text(body,"key",256);
        if(!Uri.TryCreate(address,UriKind.Absolute,out var url)||url.Scheme is not ("https" or "http")||url.UserInfo!=""||
            url.IsLoopback||url.Query!=""||url.Fragment!=""||url.AbsolutePath!="/"||
            !discover&&(!PanelId(daemon)||!PanelId(instance))||
            key.Length<8||key.Any(char.IsWhiteSpace))
            throw new Problem(400,"请检查公网 HTTP 或 HTTPS 面板根地址、密钥和实例选择");
        if(url.Scheme=="http"&&(!body.TryGetProperty("allowHttp",out var ack)||ack.ValueKind!=JsonValueKind.True))
            throw new Problem(400,"请确认 HTTP 明文传输风险后再连接面板");
        return new(url,daemon,instance,key,true);
    }
    static Binding? Resolve(IConfiguration config,Guid server)
    {
        var section=config.GetSection("Mcsm:"+server.ToString("N"));
        if(!Uri.TryCreate(section["Address"],UriKind.Absolute,out var address)||address.UserInfo!=""||
            address.Query!=""||address.Fragment!=""||address.AbsolutePath!="/"||
            !(address.Scheme=="https"||address.Scheme=="http"&&address.IsLoopback))return null;
        var daemon=section["DaemonId"];var instance=section["InstanceId"];var key=section["Key"];
        if(string.IsNullOrWhiteSpace(key)||!Regex.IsMatch(daemon??"",@"\A[a-fA-F0-9]{32}\z")||
            !Regex.IsMatch(instance??"",@"\A[a-fA-F0-9]{32}\z"))return null;
        foreach(var other in config.GetSection("Mcsm").GetChildren())
            if(other.Key!=section.Key&&string.Equals(other["InstanceId"],instance,StringComparison.OrdinalIgnoreCase)
                &&string.Equals(other["DaemonId"],daemon,StringComparison.OrdinalIgnoreCase))
                throw new Problem(409,"MCSM 实例重复绑定，请中心核对");
        return new(address,daemon!,instance!,key);
    }
    public static bool Bound(IConfiguration config,Guid server)=>config.GetSection("Mcsm:"+server.ToString("N"))["Address"]!=null;
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(4),MaxResponseContentBufferSize=1024*1024};
    static async Task<JsonElement> Call(Binding b,string route,object? put=null,string query="",HttpMethod? method=null)
    {
        var url=new Uri(b.Address,"api/"+route+"?daemonId="+b.Daemon+"&uuid="+b.Instance+"&apikey="+Uri.EscapeDataString(b.Key)+query);
        using var req=new HttpRequestMessage(method??(put==null?HttpMethod.Get:HttpMethod.Put),url);
        req.Headers.Add("X-Requested-With","XMLHttpRequest");
        if(put!=null)req.Content=JsonContent.Create(put);
        using var res=await (b.Public?External:Client).SendAsync(req);
        return await PanelResponse(res);
    }
    static async Task<JsonElement> PanelResponse(HttpResponseMessage res){
        var text=await res.Content.ReadAsStringAsync();
        if(text.Contains("enableApiKey",StringComparison.OrdinalIgnoreCase) &&
            (text.Contains("disabled",StringComparison.OrdinalIgnoreCase)||text.Contains("禁用")))
            throw new Problem(403,"MCSManager 已禁用 API Key。请让面板管理员开启 enableApiKey，开启后再查询或绑定。");
        if((int)res.StatusCode is 401 or 403)
            throw new Problem(403,"MCSManager 拒绝访问，请检查密钥和实例权限。");
        if(!res.IsSuccessStatusCode)throw new Problem(502,"MCSManager 连接失败，请检查面板地址。");
        var data=JsonSerializer.Deserialize<JsonElement>(text);
        if(data.GetProperty("status").GetInt32()!=200)throw new Problem(502,"MCSManager 拒绝请求，请核对实例权限。");
        return data.GetProperty("data");
    }
    static readonly ConcurrentDictionary<Guid,byte> Busy=new();
    public static async Task<IResult> Handle(HttpContext h,Guid server,JsonElement body,IConfiguration settings)
    {
        var actor=(WorkspacePrincipal)h.Items["workspace"]!;
        var c=(NpgsqlConnection)h.Items["connection"]!;
        if(!actor.Platform&&actor.Role!="owner")throw new Problem(403,"仅服主和中心管理员可操作");
        if(Input.Id(body,"actor")!=actor.Id)throw new Problem(409,"登录身份已变化");
        string action=Input.Text(body,"action",20);
        if(action is not ("discover" or "nodeInstances" or "bind" or "unbind" or "restart" or "restartOn" or "restartOff" or "info" or "open" or "stop" or "kill" or "autoOn" or "autoOff" or "list" or "read" or "save" or "processes"))
            throw new Problem(400,"不支持此操作");
        if(action=="processes"&&!actor.Platform)throw new Problem(403,"仅中心平台管理员可查看主机进程");
        string path=body.TryGetProperty("path",out var p)&&p.ValueKind==JsonValueKind.String?p.GetString()!:"";
        bool file=action is "read" or "save";
        if(path.Length>200||path!=""&&path.Split('/').Any(x=>!Visible(x))||file&&!TextFile(path))throw new Problem(400,"仅支持实例目录中的普通文本文件");
        string? text=action=="save"?Content(body.GetProperty("text").GetString()):null;
        string? hash=action=="save"?Input.Text(body,"hash",64):null;
        int page=body.TryGetProperty("page",out var number)&&number.ValueKind==JsonValueKind.Number&&number.TryGetInt32(out int n)?n:0;
        if(page<0||page>999)throw new Problem(400,"页码不正确");
        if(!Busy.TryAdd(server,0))throw new Problem(409,"实例正在执行操作，请稍后重试");
        try{
            if(action is not ("info" or "list" or "read" or "discover" or "nodeInstances") &&
               (await Query(c,"SELECT 1 FROM station_panel_update WHERE server_id=@p0 AND NOT finished",server)).Count>0)
                throw new Problem(409,"插件正在更新，完成前不能修改实例或绑定");
            var row=(await Query(c,"""
                SELECT s.center_locked,s.maintenance,s.process_owner,s.process_revision,n.token_hash,
                    s.credential_revision,s.deploy_mode,w.id AS space,p.endpoint,p.instance,p.daemon,p.protected_key
                FROM station_server s JOIN station_workspace_server ws ON ws.server_id=s.id
                JOIN station_workspace w ON w.id=ws.workspace_id
                LEFT JOIN station_node_credential n ON n.server_id=s.id
                LEFT JOIN station_panel_binding p ON p.server_id=s.id AND p.workspace_id=w.id
                    AND p.revision=s.credential_revision AND s.deploy_mode='mcsm'
                WHERE s.id=@p0 AND station_operable(s.id) AND s.retired_at IS NULL AND s.game_kind='classified' AND (@p1 OR w.owner_id=@p2)
                """,server,actor.Platform,actor.Id)).SingleOrDefault()??throw new Problem(403,"无此服的管理权限");
            if(row["center_locked"] is true&&!actor.Platform)throw new Problem(403,"中心已锁定");
            if((row["maintenance"] is true||row["center_locked"] is true)&&action is "open" or "autoOn" or "restart" or "restartOn")throw new Problem(409,"维护或锁定期间禁止启动");
            var panel=Resolve(settings,server);
            if(Bound(settings,server)&&panel==null)throw new Problem(409,"中心尚未完整配置 MCSM 绑定");
            if(action is "discover" or "nodeInstances" or "bind" or "unbind" && (row["deploy_mode"] is not "mcsm"||panel!=null||row["process_owner"] is "managed"))
                throw new Problem(409,"仅支持未由中心预设的插件直连实例");
            var space=(Guid)row["space"]!;
            var revision=row["credential_revision"];
            IDataProtector Protector(string endpoint,string daemon,string instance){
                if(string.IsNullOrWhiteSpace(settings["Station:PanelKeys"]))throw new Problem(409,"中心尚未配置面板密钥存储");
                return h.RequestServices.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector($"panel-v1|{server}|{space}|{revision}|{endpoint}|{daemon}|{instance}");
            }
            if(panel==null&&row["endpoint"] is string endpoint&&action is not ("discover" or "nodeInstances" or "bind" or "unbind")){
                var daemon=(string)row["daemon"]!;var instance=(string)row["instance"]!;
                try{panel=new(new Uri(endpoint),daemon,instance,Protector(endpoint,daemon,instance).Unprotect((string)row["protected_key"]!),true);}
                catch(System.Security.Cryptography.CryptographicException){throw new Problem(409,"请重新绑定面板");}
            }
            if(panel!=null&&row["process_owner"] is "managed")throw new Problem(409,"已由本地节点接管，请勿重复控制");
            if(action=="save"&&(!TextFile(path)||path.EndsWith(".log",StringComparison.OrdinalIgnoreCase)))throw new Problem(403,"日志只读");
            string audit="instance."+action;
            var ip=h.Connection.RemoteIpAddress?.ToString();
            await Audit(c,server,actor.Id.ToString(),actor.Role,audit+".requested",server.ToString(),"",null,new{path,hash,page},ip);
            try{
                object result;
                if(action is "discover" or "nodeInstances"){
                    var b=ParseBinding(body,true);
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(h.RequestAborted);
                    timeout.CancelAfter(TimeSpan.FromSeconds(10));
                    result=await Discover(b,action=="nodeInstances"?Input.Text(body,"daemon",32):null,page,timeout.Token);
                }else if(action=="bind"){
                    var b=ParseBinding(body);
                    var encrypted=Protector(b.Address.AbsoluteUri,b.Daemon,b.Instance).Protect(b.Key);
                    await Panel(b,"info",body,"",0,null,null);
                    foreach(var other in settings.GetSection("Mcsm").GetChildren())
                        if(string.Equals(other["InstanceId"],b.Instance,StringComparison.OrdinalIgnoreCase)
                            &&string.Equals(other["DaemonId"],b.Daemon,StringComparison.OrdinalIgnoreCase))
                            throw new Problem(409,"此实例已被中心绑定");
                    try{
                        var saved=await Query(c,"""
                            INSERT INTO station_panel_binding(server_id,workspace_id,revision,endpoint,daemon,instance,protected_key)
                            SELECT s.id,ws.workspace_id,s.credential_revision,@p3,@p4,@p5,@p6 FROM station_server s
                            JOIN station_workspace_server ws ON ws.server_id=s.id
                            WHERE s.id=@p0 AND ws.workspace_id=@p1 AND s.credential_revision=@p2 AND s.deploy_mode='mcsm'
                            ON CONFLICT(server_id) DO UPDATE SET workspace_id=excluded.workspace_id,revision=excluded.revision,
                                endpoint=excluded.endpoint,daemon=excluded.daemon,instance=excluded.instance,protected_key=excluded.protected_key
                            RETURNING server_id
                            """,server,space,revision,b.Address.AbsoluteUri,b.Daemon,b.Instance,encrypted);
                        if(saved.Count!=1)throw new Problem(409,"接入信息有变化，请刷新");
                    }catch(PostgresException e) when(e.SqlState=="23505"){throw new Problem(409,"实例已绑定到其他逻辑服");}
                    result=new{bound=true};
                }else if(action=="unbind"){
                    await Query(c,"DELETE FROM station_panel_binding WHERE server_id=@p0 AND workspace_id=@p1 AND revision=@p2",server,space,revision);
                    result=new{bound=false};
                }else if(panel!=null)result=await Panel(panel,action,body,path,page,text,hash);
                else if(action is "list" or "read" or "save" or "processes" && row["token_hash"] is string key)
                    result=await Pull(server,key,new{action,path,page,text,hash});
                else throw new Problem(409,"需要绑定 MCSM 实例或新版独立节点");
                await Audit(c,server,actor.Id.ToString(),actor.Role,audit+".success",server.ToString(),"",null,new{path,hash=text==null?null:Digest(text)},ip);
                return Results.Ok(result);
            }catch(Exception ex){
                await Audit(c,server,actor.Id.ToString(),actor.Role,audit+".failed",server.ToString(),"",null,new{path},ip);
                if(ex is Problem)throw;
                throw new Problem(502,"未收到有效回执，请刷新确认实际状态");
            }
        }finally{Busy.TryRemove(server,out _);}
    }
    static bool Visible(string name)=>name.Length is >0 and <=160 && name==name.Trim() && !name.StartsWith('.')&&!name.EndsWith('.')&&
        !Regex.IsMatch(name,@"[/\\:*?""<>|%\p{Cc}]|^(station|stationbridge|secrets|con|prn|nul|aux|com[0-9]|lpt[0-9])(\.|$)|token|secret|credential|private|password|\.pem$|\.key$|\.pfx$|\.env$",RegexOptions.IgnoreCase);
    static bool TextFile(string path)=>Regex.IsMatch(path,@"\.(txt|log|ini|json|ya?ml|cfg|properties)$",RegexOptions.IgnoreCase)
        && !Regex.IsMatch(path,@"(^|/)(admins\.ini|bans\.ini|server\.json|host\.json|.*\.runtimeconfig\.json|.*\.deps\.json)$",RegexOptions.IgnoreCase);
    static string Content(string? value)
    {
        if(value==null||Encoding.UTF8.GetByteCount(value)>65536||value.Contains('\0')||
            Regex.IsMatch(value,@"(?i)(password|passwd|api[_-]?key|secret|token|authorization|private key|bearer\s+)[\s"":=]"))
            throw new Problem(400,"仅支持 64 KB 内且不含凭据的文本");
        return value;
    }
    static async Task<object> Panel(Binding b,string action,JsonElement body,string path,int page,string? text,string? hash)
    {
        if(action=="list"){
            var d=await Call(b,"files/list",null,"&target="+Uri.EscapeDataString("/"+path)+"&page="+page+"&page_size=50");
            var items=d.GetProperty("items").EnumerateArray().Where(x=>Visible(x.GetProperty("name").GetString()!)).Select(x=>{
                string name=x.GetProperty("name").GetString()!;
                return new{name,folder=x.GetProperty("type").GetInt32()==0,size=x.GetProperty("size").GetInt64(),readable=TextFile(name)};
            }).ToArray();
            return new{items,total=d.GetProperty("total").GetInt32()};
        }
        if(action is "read" or "save"){
            var target="/"+path;
            string current=Content((await Call(b,"files/",new{target})).GetString());
            if(action=="read")return new{text=current,hash=Digest(current)};
            if(hash!=Digest(current))throw new Problem(409,"文件已变化，请重新读取");
            if((await Call(b,"files/",new{target,text})).ValueKind!=JsonValueKind.True)throw new Problem(502,"保存失败");
            return new{hash=Digest(text!)};
        }
        var state=await Call(b,"instance");
        if(!string.Equals(state.GetProperty("instanceUuid").GetString(),b.Instance,StringComparison.OrdinalIgnoreCase))throw new Problem(409,"面板返回的实例不匹配");
        var status=state.GetProperty("status").GetInt32();
        var events=state.GetProperty("config").GetProperty("eventTask");
        bool auto=events.GetProperty("autoStart").GetBoolean();
        int pid=0;
        if(state.TryGetProperty("processInfo",out var proc)&&proc.ValueKind==JsonValueKind.Object&&proc.TryGetProperty("pid",out var raw)&&raw.ValueKind==JsonValueKind.Number)pid=raw.GetInt32();
        var stamp=Digest(b.Instance+"|"+status+"|"+pid+"|"+state.GetProperty("started").GetRawText()+"|"+events.GetRawText());
        if(action=="info")return new{status,auto,pid,stamp,restart=events.GetProperty("autoRestart").GetBoolean()};
        if(Input.Text(body,"stamp",64)!=stamp)throw new Problem(409,"进程信息已变化，请刷新");
        if(action is "autoOn" or "autoOff" or "restartOn" or "restartOff"){
            var update=new{autoStart=action is "autoOn" or "autoOff"?action=="autoOn":auto,autoRestart=action is "restartOn" or "restartOff"?action=="restartOn":events.GetProperty("autoRestart").GetBoolean(),autoRestartMaxTimes=events.GetProperty("autoRestartMaxTimes").GetInt32()};
            await Call(b,"protected_instance/instance_update",new{eventTask=update});
        }else{
            if(action=="open"?status!=0:action is "stop" or "restart"?status!=3:action!="kill"||status is not (1 or 3))throw new Problem(409,"当前实例状态不允许该操作");
            await Call(b,"protected_instance/"+action);
        }
        return new{accepted=true};
    }
    sealed class Pending(string key,object job){
        public string Key=key;
        public object Job=job;
        public Guid Id=Guid.NewGuid();
        public bool Sent;
        public TaskCompletionSource<JsonElement> Completion=new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    static readonly ConcurrentDictionary<Guid,Pending> Jobs=new();
    static async Task<object> Pull(Guid server,string key,object job){
        var pending=new Pending(key,job);
        Jobs[server]=pending;
        try{
            var result=await pending.Completion.Task.WaitAsync(TimeSpan.FromSeconds(8));
            if(result.TryGetProperty("error",out _))throw new Problem(409,"节点拒绝操作，请检查文件权限、文本内容和版本");
            return result;
        }finally{Jobs.TryRemove(server,out _);}
    }
    public static void Map(WebApplication app,NpgsqlDataSource db)
    {
        app.MapPost("/node/{id:guid}/desk",async(HttpContext h,Guid id,JsonElement body)=>{
            var token=ProcessRoutes.NodeToken(h);
            if(token==null)return Results.Unauthorized();
            var key=Digest(token);
            if(!Jobs.TryGetValue(id,out var pending)||pending.Key!=key)return Results.NoContent();
            await using var c=await db.OpenConnectionAsync();
            if((await Query(c,"SELECT 1 FROM station_node_credential WHERE server_id=@p0 AND token_hash=@p1",id,key)).Count!=1)return Results.Unauthorized();
            lock(pending){
                if(pending.Sent){
                    if(body.TryGetProperty("id",out var jid)&&jid.GetString()==pending.Id.ToString()&&body.TryGetProperty("result",out var value))
                        pending.Completion.TrySetResult(value.Clone());
                    return Results.NoContent();
                }
                pending.Sent=true;
                return Results.Ok(new{id=pending.Id,job=pending.Job});
            }
        });
    }
}
