// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Diagnostics;

[assembly:System.Reflection.AssemblyVersion("6.1.7.0")]
public static class Setup
{
    const string Center="https://station.example.org";
    static readonly string Self=typeof(Setup).Assembly.Location;
    static readonly string Root=Path.GetDirectoryName(Self);
    static readonly string[] Common={"Plugins/Station.Game.Classified.dll","Station/mode.txt","部署说明.txt","启动与目录说明.txt"};
    static readonly string[] Node={"Station/Station.Node.exe","Station/server.json","Station/host.json","Station/secrets/server.token","启动节点.cmd"};
    static readonly string[] Managed={"Station/ServiceSetup.ps1","Station/release.cer"};
    static string Local(string root,string relative){return Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar));}
    static string ModeName(string mode){
        switch(mode){
            case "managed":return "独立服务器 · 守护程序启停游戏";
            case "platform":return "云面板启动游戏 · 独立节点同步";
            case "mcsm":return "固定启动 · 仅插件直连";
            default:throw new InvalidDataException("安装方式无效，请重新下载。");
        }
    }
    static void CheckPath(string path){
        for(string p=path;p!=null;p=Path.GetDirectoryName(p)){
            try{if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("安装路径含链接，请使用真实游戏目录。");}
            catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
    }
    static void Preflight(string root){
        if(!File.Exists(Local(root,"SCP Classified Site.exe"))||!Directory.Exists(Local(root,"SCP Classified Site_Data")))
            throw new IOException("请将本安装器放到 SCP Classified Site.exe 所在的游戏根目录。");
        CheckPath(root);
        foreach(var name in new[]{"Station","Plugins","StationBridge",".station-root.lock","启动节点.cmd","部署说明.txt","启动与目录说明.txt","Plugins/Station.Game.Classified.dll","Station/Station.Node.exe"})
            CheckPath(Local(root,name));
        foreach(var file in new[]{".station-root.lock","Station/Station.Node.exe","Plugins/Station.Game.Classified.dll","SCP Classified Site.exe"}){
            string path=Local(root,file);
            if(File.Exists(path))using(var handle=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None)){}
        }
        if(Directory.Exists(Local(root,"Station"))||File.Exists(Local(root,"Station")))
            throw new IOException("此目录已有 Station。切换方式前请停止旧守护和游戏，将原 Station 文件夹备份并移出游戏目录。仅升级请使用后台更新功能。");
        foreach(var name in new[]{"部署说明.txt","启动与目录说明.txt","启动节点.cmd","Plugins/Station.Game.Classified.dll"})
            if(File.Exists(Local(root,name))||Directory.Exists(Local(root,name)))throw new IOException("请先备份并移出已有的 "+name+"，安装器不会覆盖它。");
        if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<16*1024*1024)throw new IOException("安装至少需要 16 MB 剩余空间。");
        string probe=Local(root,".station-check-"+Guid.NewGuid().ToString("N"));
        using(var fs=new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
    }
    static byte[] Download(string ticket){
        // .NET Framework captures the protocol when constructing each request.
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        return Fetch((HttpWebRequest)WebRequest.Create(Center+"/station/setup/exchange"),ticket);
    }
    static byte[] Fetch(HttpWebRequest request,string ticket){
        request.AllowAutoRedirect=false;request.Method="POST";request.ContentLength=0;
        request.Timeout=25000;request.ReadWriteTimeout=25000;
        request.Headers.Add("X-Station-Setup",ticket);
        using(var response=(HttpWebResponse)request.GetResponse()){
            if(response.StatusCode!=HttpStatusCode.OK||response.ContentType!="application/zip")throw new IOException("中心未返回安装包，请检查网络或代理。");
            using(var stream=response.GetResponseStream())
            using(var buffer=new MemoryStream()){
                var block=new byte[16384];int n;
                while((n=stream.Read(block,0,block.Length))>0){
                    if(buffer.Length+n>8*1024*1024)throw new IOException("下载文件过大。");
                    buffer.Write(block,0,n);
                }
                return buffer.ToArray();
            }
        }
    }
    static void Verify(string path,string pin){
        using(var sha=SHA256.Create())using(var stream=File.OpenRead(path))
            if(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=pin)
                throw new InvalidDataException("发布文件校验失败。请从管理中心下载最新版安装器。");
    }
    // Only fixed station files are accepted. No commands from the archive are executed.
    public static void Install(string root,string mode,string id,byte[] zip){
        Preflight(root);
        ModeName(mode);
        var required=new List<string>(Common);
        if(mode=="mcsm")required.Add("Station/direct.txt");
        else required.AddRange(Node);
        if(mode=="managed")required.AddRange(Managed);
        var remaining=new HashSet<string>(required,StringComparer.Ordinal);
        string stage=Local(root,"Station安装暂存-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var moved=new Stack<string>();
        try{
            using(var archive=new ZipArchive(new MemoryStream(zip),ZipArchiveMode.Read)){
                foreach(var entry in archive.Entries){
                    if(!remaining.Remove(entry.FullName)||entry.Length<1||entry.Length>4*1024*1024)throw new InvalidDataException("安装包文件清单异常。");
                    string path=Local(stage,entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using(var input=entry.Open())using(var output=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        var b=new byte[16384];int n;
                        while((n=input.Read(b,0,b.Length))>0){
                            if(output.Length+n>entry.Length)throw new InvalidDataException("文件长度异常。");
                            output.Write(b,0,n);
                        }
                        if(output.Length!=entry.Length)throw new InvalidDataException("文件下载不完整。");
                    }
                }
            }
            if(remaining.Count!=0||File.ReadAllText(Local(stage,"Station/mode.txt")).Trim()!=mode)
                throw new InvalidDataException("部署方式或文件清单不匹配，请重新下载。");
            Verify(Local(stage,Common[0]),ReleasePins.Plugin);
            if(mode=="mcsm"){
                var config=File.ReadAllLines(Local(stage,"Station/direct.txt"));
                if(config.Length!=3||config[0]!=Center||Guid.Parse(config[1])!=Guid.Parse(id)||config[2].Length!=64)
                    throw new InvalidDataException("直连配置不匹配。");
            }else{
                Verify(Local(stage,Node[0]),ReleasePins.Node);
                if(mode=="managed"){
                    Verify(Local(stage,Managed[1]),ReleasePins.Certificate);
                    Verify(Local(stage,Managed[0]),ReleasePins.ServiceScript);
                }
                var config=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Local(stage,Node[1])));
                if((string)config["Center"]!=Center||(string)config["Mode"]!=mode||Guid.Parse((string)config["ServerId"])!=Guid.Parse(id)||
                    (string)config["GameRoot"]!=".."||File.ReadAllText(Local(stage,Node[3])).Trim().Length!=64)throw new InvalidDataException("节点配置不匹配。");
            }
            Preflight(root);
            Directory.CreateDirectory(Local(root,"Plugins"));
            foreach(var name in required){
                if(name.StartsWith("Station/",StringComparison.Ordinal))continue;
                string to=Local(root,name);
                CheckPath(to);File.Move(Local(stage,name),to);moved.Push(name);
            }
            Directory.Move(Local(stage,"Station"),Local(root,"Station"));
        }catch{
            while(moved.Count>0){string name=moved.Pop();File.Move(Local(root,name),Local(stage,name));}
            throw;
        }finally{
            foreach(var name in required){
                string p=Local(stage,name);
                if(File.Exists(p))File.Delete(p);
            }
            foreach(var sub in new[]{"Station/secrets","Station","Plugins",""}){
                var p=Local(stage,sub);
                if(Directory.Exists(p))Directory.Delete(p,false);
            }
        }
    }
    static string Explain(WebException e){
        var response=e.Response as HttpWebResponse;
        if(response!=null)switch((int)response.StatusCode){
            case 410:return "安装授权已过期或已用过，请重新下载安装器。";
            case 403:return "没有权限，或该服已锁定。请在后台确认。";
            case 409:return "部署设置、端口或绑定已变化，请刷新并重新下载。";
        }
        switch(e.Status){
            case WebExceptionStatus.NameResolutionFailure:return "无法解析管理中心域名，请检查 DNS。";
            case WebExceptionStatus.TrustFailure:return "Windows 无法验证中心证书。请检查系统日期、受信任的根证书和网络代理。";
            case WebExceptionStatus.SecureChannelFailure:return "与中心的 TLS 1.2 握手失败。请检查系统是否支持 TLS 1.2，以及代理或防火墙是否拦截 HTTPS。";
            case WebExceptionStatus.Timeout:return "连接中心超时，请检查服务器能否访问 "+Center;
        }
        return "无法下载安装包，请检查中心地址与网络。"+(response==null?"":"响应码 "+(int)response.StatusCode);
    }
    // The Windows loader keeps the running EXE open. Recycle just this installer
    // after exit, and keep it if its contents or path attributes have changed.
    static void ScheduleRecycle(){
        CheckPath(Self);
        if(!string.Equals(Path.GetExtension(Self),".exe",StringComparison.OrdinalIgnoreCase))throw new IOException();
        var system=Environment.SystemDirectory;
        const string script=@"$ErrorActionPreference='Stop'
try {
  $process=Get-Process -Id ([int]$env:STATION_SETUP_PARENT) -ErrorAction SilentlyContinue
  if($process -and !$process.WaitForExit(15000)){throw '安装器未退出'}
  $path=$env:STATION_SETUP_FILE
  $file=Get-Item -LiteralPath $path -Force
  if($file.Extension -ne '.exe' -or $file.PSIsContainer -or $file.FullName -ne $path){throw '安装器路径已改变'}
  for($item=$file;$item;$item=if($item -is [IO.FileInfo]){$item.Directory}else{$item.Parent}){
    if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw '路径已改变'}
  }
  if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $env:STATION_SETUP_HASH){throw '文件已改变'}
  Add-Type -AssemblyName Microsoft.VisualBasic
  [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($path,'OnlyErrorDialogs','SendToRecycleBin','ThrowException')
  if(Test-Path -LiteralPath $path){throw '回收失败'}
}catch{
  Write-Host '部署已完成，安装器未能自动移入回收站。请手动回收本次安装器。'
  Start-Sleep -Seconds 6
  exit 3
}";
        var start=new ProcessStartInfo(Path.Combine(system,@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -Command \""+script+"\""){UseShellExecute=false,WorkingDirectory=system};
        start.EnvironmentVariables["STATION_SETUP_PARENT"]=Process.GetCurrentProcess().Id.ToString();
        start.EnvironmentVariables["STATION_SETUP_FILE"]=Self;
        using(var sha=SHA256.Create())using(var stream=File.OpenRead(Self))
            start.EnvironmentVariables["STATION_SETUP_HASH"]=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        using(var helper=Process.Start(start))if(helper==null)throw new IOException("回收服务未启动");
    }
    static string RegisterService(){
        string script=Local(Root,Managed[0]);
        CheckPath(script);
        using(var hold=File.Open(script,FileMode.Open,FileAccess.Read,FileShare.Read)){
            Verify(script,ReleasePins.ServiceScript);
            var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \""+script+"\" -Automatic"){
                UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory,RedirectStandardOutput=true};
            using(var process=Process.Start(start)){
                if(process==null)return null;
                var result=process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                if(process.ExitCode!=0)return null;
                if(result.Contains("Started LocalSystem"))return "运行账户为 Windows 本地系统（LocalSystem）。";
                if(!result.Contains(@"Started NT SERVICE\StationNode_"))return null;
                return (result.Contains("Fallback:permissions")?"游戏目录权限不适合使用系统账户。":"系统账户注册或启动失败。")+
                    "已改用本服的 Windows 专用账户。若无 hosts 写权限，域名代解析无法写入。";
            }
        }
    }
    [STAThread] static int Main(){
        string message;
        try{
            if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
                throw new UnauthorizedAccessException();
            if(!Console.IsOutputRedirected)Console.OutputEncoding=new UTF8Encoding(false);
            string trailer;
            using(var r=File.OpenRead(Self)){r.Seek(-111,SeekOrigin.End);using(var reader=new StreamReader(r,Encoding.ASCII))trailer=reader.ReadToEnd();}
            if(trailer.Length!=111||!trailer.StartsWith("ST1147:"))throw new InvalidDataException("请从服主管理中心下载本服专用安装器。");
            string id=Guid.ParseExact(trailer.Substring(7,32),"N").ToString();
            string mode=trailer.Substring(39,8).Trim();
            Console.WriteLine("站点 1147 · 一键部署 "+typeof(Setup).Assembly.GetName().Version+"\r\n"+Root);
            Preflight(Root);
            Console.WriteLine("逻辑服 "+id+"\r\n方式 "+ModeName(mode)+"\r\n管理员权限已确认。");
            Console.WriteLine("正在连接中心并下载已发布版本…");
            var pack=Download(trailer.Substring(47));
            Console.WriteLine("正在校验文件和部署配置…");
            Install(Root,mode,id,pack);
            string serviceInfo=null;
            if(mode=="managed"){
                Console.WriteLine("正在注册并启动本服的 Windows 自动服务…");
                try{serviceInfo=RegisterService();}catch(Exception error){Console.Error.WriteLine(error.Message);}
                if(serviceInfo==null){
                    MessageBox.Show("部署文件已安装，但未确认开机服务已启动。请在 Windows 服务中检查 StationNode_"+Guid.Parse(id).ToString("N")+
                        "。\r\n若未运行，可双击「启动节点.cmd」手动启动。请查看「启动与目录说明.txt」，无需重新安装。",
                        "站点 1147 · 服务注册未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return 4;
                }
                serviceInfo="服务名 StationNode_"+Guid.Parse(id).ToString("N")+"\r\n"+serviceInfo;
                Console.WriteLine(serviceInfo);
                try{File.AppendAllText(Local(Root,"启动与目录说明.txt"),"\r\n"+serviceInfo+"\r\n");}
                catch(IOException){Console.Error.WriteLine("服务已启动，未能追加目录说明。");}
                catch(UnauthorizedAccessException){Console.Error.WriteLine("服务已启动，目录说明只读。");}
            }
            message="部署完成。\r\n"+(mode=="mcsm"?"请按原面板启动游戏。":mode=="managed"?"守护服务已启动并设为开机自启。可在网页开启游戏的「开机恢复」。":"请双击「启动节点.cmd」，游戏仍由云面板启动。")+"\r\n请查看根目录的「启动与目录说明.txt」。";
            Console.WriteLine(message);
            try{
                ScheduleRecycle();
            }catch{
                MessageBox.Show(message+"\r\n系统未能回收安装器。关闭后可手动删除此安装器。","站点 1147 · 安装完成");
                return 3;
            }
            System.Threading.Thread.Sleep(3500);
            return 0;
        }catch(WebException e){message=Explain(e);}
        catch(UnauthorizedAccessException){message="当前账号无写入权限，请检查游戏目录权限，或以管理员身份运行。";}
        catch(IOException e){message="请确认已停服、目录可写且文件未被占用。\r\n"+e.Message;}
        catch(InvalidDataException e){message=e.Message;}
        catch(Exception){message="安装器或配置文件不完整，请从中心重新下载。";}
        MessageBox.Show(message+"\r\n未完成安装，已保留安装器。","站点 1147 · 部署失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        return 1;
    }
}
