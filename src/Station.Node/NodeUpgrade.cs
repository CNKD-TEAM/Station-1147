// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using Station.Local;

// The launcher stays in place. Only an authenticated, signed Station.Node worker
// can be selected. Every restart verifies the selected file again.
sealed class NodeUpgrade
{
    internal const int SwitchWorker=42;
    readonly DeploymentProfile profile;
    readonly string prefix;
    readonly Version baseline=typeof(NodeUpgrade).Assembly.GetName().Version;
    string trial,job,lastResult;
    DateTime deadline;
    internal bool Enabled {get {return profile.Mode=="managed"&&profile.ReleasePublicCert!=null;}}
    internal NodeUpgrade(DeploymentProfile profile){
        this.profile=profile;
        prefix=Path.Combine(Path.GetDirectoryName(typeof(NodeUpgrade).Assembly.Location),"node-"+Guid.Parse(profile.ServerId).ToString("N"));
    }
    static void Put(string path,byte[] bytes){
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllBytes(temp,bytes);
        try{if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static void Put(string path,string value){Put(path,System.Text.Encoding.ASCII.GetBytes(value));}
    static string Read(string path){
        if(!File.Exists(path))return "";
        if(new FileInfo(path).Length>2048)throw new InvalidDataException();
        return File.ReadAllText(path).Trim();
    }
    static bool Valid(string version){
        Version parsed;
        return Version.TryParse(version,out parsed)&&parsed.Revision<0&&parsed.Build>=0&&parsed.ToString()==version;
    }
    void Verify(string version,byte[] content,string signature){
        using(var cert=new X509Certificate2(profile.ReleasePublicCert)){
            var manifest=new ReleaseManifest{Game="station-node",Version=version,Length=content.Length,
                Digest=ReleaseManifest.Hash(content),Signature=signature};
            if(!manifest.Verify(cert,content))throw new InvalidDataException("守护发布签名不匹配");
        }
    }
    string Active(){
        string version=Read(prefix+".active");
        return Valid(version)&&new Version(version)>baseline?version:null;
    }
    internal Process Start(bool interactive){
        if(!Enabled)return StartProcess(typeof(NodeUpgrade).Assembly.Location,interactive);
        string version=trial??Active();
        if(version!=null){
            try{
                string file=prefix+"-"+version+".exe";
                using(var handle=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    if(handle.Length>ReleaseManifest.MaxBytes)throw new InvalidDataException();
                    Verify(version,File.ReadAllBytes(file),Read(file+".sig"));
                    var name=System.Reflection.AssemblyName.GetAssemblyName(file);
                    if(name.Name!="Station.Node"||name.Version.ToString(3)!=version)throw new InvalidDataException();
                    return StartProcess(file,interactive);
                }
            }catch(Exception ex){
                Console.Error.WriteLine("[Station] 新守护无法验证或启动，保留原版本。"+ex.GetType().Name);
                if(trial!=null){Rollback();return Start(interactive);}
            }
        }
        return StartProcess(typeof(NodeUpgrade).Assembly.Location,interactive);
    }
    Process StartProcess(string exe,bool interactive){
        var start=new ProcessStartInfo(exe,"run-worker \""+profile.ProfilePath+"\""){
            WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,CreateNoWindow=!interactive
        };
        if(!Environment.UserInteractive)start.EnvironmentVariables["STATION_SERVICE"]="1";
        start.EnvironmentVariables["STATION_UPDATE_RESULT"]=lastResult??"";
        start.EnvironmentVariables["STATION_UPDATE_TRIAL"]=trial==null?"":job;
        deadline=DateTime.UtcNow.AddSeconds(65);
        return Process.Start(start);
    }
    void Rollback(){
        lastResult=job+".rollback";trial=null;
        Console.Error.WriteLine("[Station] 新守护未通过启动检查，恢复之前的版本。");
    }
    internal bool Restart(Process process){
        if(trial!=null){
            if(Active()==trial){trial=null;lastResult=null;}
            else if(process.HasExited||DateTime.UtcNow>=deadline){
                if(!process.HasExited){process.Kill();process.WaitForExit();}
                Rollback();return true;
            }
        }
        if(!process.HasExited||process.ExitCode!=SwitchWorker||!Enabled)return false;
        var fields=Read(prefix+".pending").Split(' ');
        Guid parsed;
        if(fields.Length!=2||!Guid.TryParseExact(fields[0],"N",out parsed)||!Valid(fields[1])||
           new Version(fields[1])<=new Version(Active()??baseline.ToString(3)))return false;
        job=fields[0];trial=fields[1];lastResult=null;
        return true;
    }

    // Worker side. Only the fixed policy origin is used, never a URL supplied in a response.
    bool testing=!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STATION_UPDATE_TRIAL"));
    string result=Environment.GetEnvironmentVariable("STATION_UPDATE_RESULT");
    internal void Headers(HttpWebRequest request){
        if(!Enabled)return;
        request.Headers["X-Station-Node-Updater"]="1";
        if(testing)request.Headers["X-Station-Node-Trial"]="1";
        if(!string.IsNullOrEmpty(result))request.Headers["X-Station-Node-Result"]=result;
    }
    internal void Policy(WebResponse response,Uri endpoint,Supervisor supervisor){
        if(!Enabled)return;
        if(testing){
            Put(prefix+".active",baseline.ToString(3));
            testing=false;
            Console.WriteLine("[Station] 新版守护已连接中心。");
            return;
        }
        string id=response.Headers["X-Station-Node-Job"],target=response.Headers["X-Station-Node-Target"];
        Guid parsed;
        if(!Guid.TryParseExact(id,"N",out parsed)||!Valid(target)||new Version(target)<=baseline)return;
        try{
            if(!supervisor.WhileStopped(delegate{}))throw new InvalidOperationException();
            var req=(HttpWebRequest)WebRequest.Create(endpoint);
            req.AllowAutoRedirect=false;req.Timeout=15000;req.ReadWriteTimeout=15000;
            req.Headers["Authorization"]="Bearer "+profile.Token;
            req.Headers["X-Station-Process-Owner"]="managed";
            req.Headers["X-Station-Node-Version"]=baseline.ToString(3);
            req.Headers["X-Station-Node-Download"]=id;
            Headers(req);
            using(var reply=req.GetResponse())
            using(var reader=new BinaryReader(reply.GetResponseStream())){
                var bytes=reader.ReadBytes(ReleaseManifest.MaxBytes+1);
                var signature=reply.Headers["X-Station-Node-Signature"];
                Verify(target,bytes,signature);
                string file=prefix+"-"+target+".exe";
                Put(file,bytes);Put(file+".sig",signature);
                if(!supervisor.WhileStopped(delegate{
                    Put(prefix+".pending",id+" "+target);
                    Console.WriteLine("[Station] 签名验证通过，正在切换守护版本 "+target);
                    Environment.Exit(SwitchWorker);
                }))throw new InvalidOperationException();
            }
        }catch(Exception ex){
            result=id+".failed";
            Console.Error.WriteLine("[Station] 守护升级未完成，继续使用原版本。"+ex.GetType().Name);
        }
    }
}
