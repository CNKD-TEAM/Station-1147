// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Security;
using System.Security.AccessControl;
using System.Security.Authentication;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Station.Local;

[assembly: System.Reflection.AssemblyVersion("5.18.8.0")]
[assembly: System.Reflection.AssemblyFileVersion("5.18.8.0")]

class Node
{
    static readonly string NodeVersion=typeof(Node).Assembly.GetName().Version.ToString(3);
    static volatile string snapshot;
    static string pipe,path;
    static Uri endpoint;
    static string token;
    static Supervisor supervisor;
    static NodeUpgrade upgrade;
    static EventSpool events;
    static FileStream instanceLock;
    static FileStream rootLock;
    static string processOwnership;
    static void Main(string[] args)
    {
        try { Run(args); }
        catch(Exception error)
        {
            Console.Error.WriteLine("Station Node: "+error.GetType().Name+" "+error.Message);
            Environment.ExitCode=1;
        }
    }

    static void Run(string[] args)
    {
        if(args.Length==3&&args[0]=="service"&&args[2].StartsWith("StationNode_",StringComparison.Ordinal)){
            System.ServiceProcess.ServiceBase.Run(new DeploymentHost(args[1],args[2]));return;
        }
        if(args.Length==2)
        {
            switch(args[0]){
                case "inspect-classified":ClassifiedRoot.Inspect(args[1]);return;
                case "check-host":
                    foreach(var profile in DeploymentProfile.ReadManifest(args[1]))
                        Console.WriteLine(profile.ServerId+" "+profile.Mode+" UDP "+profile.GamePort+" "+profile.GameRoot);
                    return;
                case "run-profile":
                    var entry=DeploymentProfile.Read(args[1]);
                    if(entry.Mode=="managed"&&entry.ReleasePublicCert!=null){
                        DeploymentHost.RunConsole(args[1],true);return;
                    }
                    entry.Apply();break;
                case "run-worker":
                    var worker=DeploymentProfile.Read(args[1]);
                    upgrade=new NodeUpgrade(worker);worker.Apply();break;
                case "host":DeploymentHost.RunConsole(args[1]);return;
                case "service":System.ServiceProcess.ServiceBase.Run(new DeploymentHost(args[1]));return;
            }
        }
        Guid server=Guid.Parse(Transport.Setting("SERVER_ID"));
        pipe="Station."+server.ToString("N");
        endpoint=new Uri(Transport.Setting("CENTER").TrimEnd('/')+"/node/"+server+"/policy");
        if(endpoint.Scheme!="https" && !(endpoint.IsLoopback&&endpoint.Scheme=="http"))throw new ArgumentException("HTTPS required");
        token=Transport.Setting("NODE_TOKEN");
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        string dir=Path.Combine(Environment.GetEnvironmentVariable("STATION_CACHE_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Station"),server.ToString("N"));
        Directory.CreateDirectory(dir);
        instanceLock=new FileStream(Path.Combine(dir,"node.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        string gameExe=Environment.GetEnvironmentVariable("STATION_GAME_EXE");
        processOwnership=string.IsNullOrWhiteSpace(gameExe)?"platform":"managed";
        string classifiedRoot=Environment.GetEnvironmentVariable("STATION_CLASSIFIED_ROOT");
        if(!string.IsNullOrWhiteSpace(classifiedRoot)){
            try { Console.OutputEncoding=new UTF8Encoding(false); }
            catch(IOException) { }
            Console.WriteLine("[Station D."+NodeVersion+"] 逻辑服 "+server+" | "+(processOwnership=="platform"?"云平台或面板启动":"节点守护启停"));
            Console.WriteLine("游戏目录 "+classifiedRoot);
            Console.WriteLine("正在连接中心 "+endpoint.Host+"，请保持此窗口运行。");
        }
        if(!string.IsNullOrWhiteSpace(classifiedRoot)){
            rootLock=ClassifiedBridge.LockRoot(classifiedRoot);
            int port;
            if(int.TryParse(Environment.GetEnvironmentVariable("STATION_GAME_PORT"),out port))
                Console.WriteLine(ClassifiedRoot.PortNotice(classifiedRoot,port));
        }
        if(!string.IsNullOrWhiteSpace(gameExe)){
            bool profileMode=args.Length==2&&(args[0]=="run-profile"||args[0]=="run-worker");
            supervisor=new Supervisor(dir,gameExe,Environment.GetEnvironmentVariable("STATION_GAME_ARGS"),profileMode);
            supervisor.StartResolution(endpoint);
            new Thread(supervisor.Run){IsBackground=true}.Start();
            new Thread(()=>Control(profileMode)){IsBackground=true}.Start();
            string releaseCert=Environment.GetEnvironmentVariable("STATION_RELEASE_PUBLIC_CERT");
            if(!string.IsNullOrWhiteSpace(releaseCert)){
                var rollout=new PluginRollout(supervisor,new Uri(endpoint,"rollout"),token,dir,Transport.Setting("PLUGIN_DIR"),releaseCert,Transport.Setting("GAME_KIND"));
                new Thread(rollout.Run){IsBackground=true}.Start();
            }
        }
        events=new EventSpool(dir,new Uri(endpoint,"events"),token);
        new Thread(events.Run){IsBackground=true}.Start();
        path=Path.Combine(dir,"policy.cache");
        if(File.Exists(path))snapshot=File.ReadAllText(path);
        if(snapshot!=null&& !string.IsNullOrWhiteSpace(classifiedRoot))Console.WriteLine("已读取缓存策略，等待中心确认。");
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        new Thread(Refresh){IsBackground=true}.Start();
        if(!string.IsNullOrWhiteSpace(classifiedRoot)){
            new Thread(()=>InstanceFiles.Run(classifiedRoot,new Uri(endpoint,"desk"),token,supervisor)){IsBackground=true}.Start();
            new Thread(()=>ReportNativeGroups(classifiedRoot)){IsBackground=true}.Start();
            new Thread(()=>NativeInventory.Run(classifiedRoot,dir,new Uri(endpoint,"native-inventory"),token)){IsBackground=true}.Start();
            new Thread(()=>MarketAgent.Run(classifiedRoot,new Uri(endpoint,"market"),token,server)){IsBackground=true}.Start();
            new ClassifiedBridge(classifiedRoot,Transport.Setting("GAME_SID"),()=>snapshot,events,Acknowledge).Run();
            return;
        }
        var acl=new PipeSecurity();acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(Transport.Setting("GAME_SID")),PipeAccessRights.ReadWrite,AccessControlType.Allow));
        using(var cert=Transport.Certificate())while(true){
            try{
                using(var p=new NamedPipeServerStream(pipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,acl)){
                    p.WaitForConnection();
                    using(var timer=new Timer(delegate{p.Dispose();},null,8000,Timeout.Infinite))
                    using(var tls=new SslStream(p,false,Transport.Verify)){
                        tls.AuthenticateAsServer(cert,true,SslProtocols.Tls12,false);
                        string payload=snapshot??"unready";
                        Transport.Send(tls,payload);
                        if(payload!="unready"){
                            string[] receipt=Transport.Receive(tls).Split(' ');Guid boot;
                            if((receipt.Length>=2&&receipt.Length<=4) && Guid.TryParse(receipt[0],out boot) && receipt[1]==Transport.Digest(payload)){
                                if(receipt.Length==4){
                                    string live=Encoding.UTF8.GetString(Convert.FromBase64String(receipt[3]));
                                    string metadata=events.Persist(boot,live);
                                    Transport.Send(tls,"station-live-ack");
                                    Acknowledge(boot,receipt[1],receipt[2],Convert.ToBase64String(Encoding.UTF8.GetBytes(metadata)));
                                }
                                else Acknowledge(boot,receipt[1],receipt.Length==3?receipt[2]:"","");
                            }
                        }
                    }
                }
            }catch(Exception e){Console.Error.WriteLine("Pipe: "+e.GetType().Name);Thread.Sleep(300);}
        }
    }
    static void ReportNativeGroups(string root)
    {
        var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
        while(true)
        {
            try
            {
                var request=(HttpWebRequest)WebRequest.Create(new Uri(endpoint,"native-group-ids"));
                request.Method="POST";request.Timeout=4500;request.ReadWriteTimeout=4500;request.AllowAutoRedirect=false;
                request.ContentType="application/json";request.Headers["Authorization"]="Bearer "+token;
                var body=Encoding.UTF8.GetBytes(serializer.Serialize(ClassifiedRoot.ReadGroupIds(root)));
                request.ContentLength=body.Length;
                using(var output=request.GetRequestStream())output.Write(body,0,body.Length);
                using(var response=request.GetResponse()){}
            }
            catch(Exception e){Console.Error.WriteLine("Native group ID inventory: "+e.GetType().Name);}
            Thread.Sleep(15000);
        }
    }
    static long HostBoot()
    {
        using(var query=new System.Management.ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))
        using(var rows=query.Get()){
            foreach(System.Management.ManagementObject os in rows)
                return System.Management.ManagementDateTimeConverter.ToDateTime((string)os["LastBootUpTime"]).ToUniversalTime().Ticks/TimeSpan.TicksPerSecond;
        }
        throw new InvalidOperationException("Windows boot time unavailable");
    }
    static void Control(bool register)
    {
        var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
        while (true)
        {
            try
            {
                Uri uri = new Uri(endpoint, "process");
                if(register){
                    var boot=(HttpWebRequest)WebRequest.Create(new Uri(endpoint,"boot"));
                    boot.Method="POST";boot.AllowAutoRedirect=false;boot.Timeout=5000;boot.ContentType="application/json";
                    boot.Headers["Authorization"]="Bearer "+token;
                    byte[] packet=Encoding.UTF8.GetBytes(serializer.Serialize(new{at=HostBoot()}));
                    boot.ContentLength=packet.Length;
                    using(var stream=boot.GetRequestStream())stream.Write(packet,0,packet.Length);
                    using(var reply=boot.GetResponse()){}
                    register=false;
                }
                var read = (HttpWebRequest)WebRequest.Create(uri);
                read.Timeout = 5000;
                read.ReadWriteTimeout = 5000;
                read.AllowAutoRedirect = false;
                read.Headers["Authorization"] = "Bearer " + token;
                long? appliedRevision=null;
                using (var response = read.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    var buffer = new char[4096];
                    int length = reader.ReadBlock(buffer, 0, buffer.Length);
                    if (length == buffer.Length) throw new InvalidDataException();
                    var settings = serializer.Deserialize<ProcessSetting>(new string(buffer, 0, length));
                    if (settings != null) {
                        supervisor.Apply(settings.revision, settings.desired, settings.reset,settings.paused);
                        supervisor.EndSession(settings.revision,settings.terminate);
                        appliedRevision=settings.revision;
                    }
                }
                var post = (HttpWebRequest)WebRequest.Create(uri);
                post.Method = "POST";
                post.Timeout = 5000;
                post.ReadWriteTimeout = 5000;
                post.AllowAutoRedirect = false;
                post.ContentType = "application/json";
                post.Headers["Authorization"] = "Bearer " + token;
                var body = Encoding.UTF8.GetBytes(serializer.Serialize(new { status = supervisor.Status, revision=appliedRevision, session=supervisor.Session,pid=supervisor.Pid,
                    elevated=new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator),
                    service=Environment.GetEnvironmentVariable("STATION_SERVICE")=="1" }));
                post.ContentLength = body.Length;
                using (var request = post.GetRequestStream()) request.Write(body, 0, body.Length);
                using (var response = post.GetResponse()) { }
            }
            catch (Exception e) { Console.Error.WriteLine("Process control: " + e.GetType().Name); }
            Thread.Sleep(3000);
        }
    }
    public sealed class ProcessSetting
    {
        public string terminate {get;set;}
        public bool paused { get; set; }
        public string desired { get; set; }
        public long revision { get; set; }
        public bool reset { get; set; }
    }
    static void Acknowledge(Guid boot,string digest,string report,string live){
        var req=(HttpWebRequest)WebRequest.Create(new Uri(endpoint,"ack"));req.Method="POST";req.Timeout=3500;req.ReadWriteTimeout=3500;req.AllowAutoRedirect=false;
        req.Headers["Authorization"]="Bearer "+token;req.ContentType="application/json";
        if(report.Length>64000||live.Length>88000)throw new InvalidDataException();
        string snapshot=Encoding.UTF8.GetString(Convert.FromBase64String(report));
        var telemetry=Encoding.UTF8.GetString(Convert.FromBase64String(live));
        if(supervisor!=null)supervisor.ObserveGame(boot,telemetry);
        byte[] body=Encoding.UTF8.GetBytes(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new { boot=boot.ToString("D"),digest=digest,snapshot=snapshot,telemetry }));req.ContentLength=body.Length;
        using(var s=req.GetRequestStream())s.Write(body,0,body.Length);using(var response=req.GetResponse()){}
    }
    internal static string DescribeFailure(Exception error)
    {
        var web=error as WebException;
        if(web==null)return error.GetType().Name;
        var response=web.Response as HttpWebResponse;
        if(response!=null){
            int code=(int)response.StatusCode;
            return "HTTP "+code+(code==401||code==403?"，请核对逻辑服与节点凭据":"");
        }
        if(web.Status==WebExceptionStatus.NameResolutionFailure)return "中心域名解析失败，请检查 DNS";
        if(web.Status==WebExceptionStatus.Timeout)return "连接中心超时";
        return web.Status.ToString();
    }
    static void Refresh()
    {
        string last=null;
        DateTime nextNotice=DateTime.MinValue;
        DateTime retryHosts=DateTime.MinValue;
        while(true){
            try{
                var req=(HttpWebRequest)WebRequest.Create(endpoint);req.Timeout=5000;req.ReadWriteTimeout=5000;req.AllowAutoRedirect=false;
                req.Headers["Authorization"]="Bearer "+token;
                req.Headers["X-Station-Process-Owner"]=processOwnership;
                req.Headers["X-Station-Node-Version"]=NodeVersion;
                upgrade?.Headers(req);
                var dns=supervisor?.Resolution;
                if(dns!=null&&DateTime.UtcNow>=retryHosts)req.Headers["X-Station-Dns-Revision"]=dns.Revision;
                using(var resp=req.GetResponse())
                using(var stream=resp.GetResponseStream())
                using(var buffer=new MemoryStream()){
                    var chunk=new byte[8192];int n;
                    while((n=stream.Read(chunk,0,chunk.Length))>0){
                        if(buffer.Length+n>4194304)throw new InvalidDataException();
                        buffer.Write(chunk,0,n);
                    }
                    string data=new UTF8Encoding(false,true).GetString(buffer.ToArray());
                    if(!data.StartsWith("station-policy-v1\n",StringComparison.Ordinal))throw new InvalidDataException();
                    if(data!=snapshot){File.WriteAllText(path+".new",data,new UTF8Encoding(false));
                        if(File.Exists(path))File.Replace(path+".new",path,null);else File.Move(path+".new",path);
                        snapshot=data;}
                    upgrade?.Policy(resp,endpoint,supervisor);
                    if(dns!=null&&resp.Headers["X-Station-Dns-Revision"]!=null){
                        try{dns.Receive(resp.Headers["X-Station-Dns-Revision"],resp.Headers["X-Station-Game-Dns"]);}
                        catch(Exception error){
                            retryHosts=DateTime.UtcNow.AddMinutes(1);
                            Console.Error.WriteLine("[Station] 中心域名同步失败，请检查 hosts 文件与写入权限。"+error.GetType().Name);
                        }
                    }
                }
                if(last!="ok")Console.WriteLine("[Station] 中心已连接，策略同步正常。");
                last="ok";
            }catch(Exception e){
                var reason=DescribeFailure(e);
                if(last!=reason||DateTime.UtcNow>=nextNotice){
                    Console.Error.WriteLine("[Station] 策略同步失败，正在重试。"+reason);
                    nextNotice=DateTime.UtcNow.AddSeconds(60);
                }
                last=reason;
            }
            Thread.Sleep(5000);
        }
    }
}













