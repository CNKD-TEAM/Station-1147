// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Station.Local;

static class InstanceFiles
{
    public sealed class Request {public string id{get;set;} public Command job{get;set;}}
    public sealed class Command {
        public string action{get;set;} public string path{get;set;} public int page{get;set;}
        public string text{get;set;} public string hash{get;set;}
    }
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    static bool Allowed(string part){
        return !String.IsNullOrEmpty(part)&&part.Length<=160&&part.Trim()==part&&!part.StartsWith(".")&&!part.EndsWith(".")&&
            !Regex.IsMatch(part,@"[/\\:*?""<>|%\p{Cc}]|^(station|stationbridge|secrets|con|prn|nul|aux|com[0-9]|lpt[0-9])(\.|$)|token|secret|credential|private|password|\.pem$|\.key$|\.pfx$|\.env$",RegexOptions.IgnoreCase);
    }
    static bool Readable(string path){
        return Regex.IsMatch(path,@"\.(txt|log|ini|json|ya?ml|cfg|properties)$",RegexOptions.IgnoreCase)&&
            !Regex.IsMatch(path,@"^(admins\.ini|bans\.ini|server\.json|host\.json|.*\.runtimeconfig\.json|.*\.deps\.json)$",RegexOptions.IgnoreCase);
    }
    static void Check(string text){
        if(text==null||text.Contains("\0")||Utf8.GetByteCount(text)>65536||Regex.IsMatch(text,@"(?i)(password|passwd|api[_-]?key|secret|token|authorization|private key|bearer\s+)[\s"":=]"))throw new InvalidDataException();
    }
    internal static object Execute(string root,Command job,Supervisor managed)
    {
        if(job.action=="processes"&&managed!=null){
            var result=new System.Collections.Generic.List<object>();
            foreach(var process in Process.GetProcesses()){
                using(process){
                    try{result.Add(new{pid=process.Id,name=process.ProcessName,memory=process.WorkingSet64,game=process.Id==managed.Pid});}
                    catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                }
            }
            return new{items=result.Take(1000).ToArray(),total=result.Count};
        }
        string path=Path.GetFullPath(root);
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        if(job.path.Length>200)throw new InvalidDataException();
        if(job.path!="")foreach(string part in job.path.Split('/')){
            if(!Allowed(part))throw new IOException();
            path=Path.Combine(path,part);
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
        if(job.action=="list"&&job.page>=0&&job.page<1000){
            var rows=new DirectoryInfo(path).EnumerateFileSystemInfos()
              .Where(x=>Allowed(x.Name)&&(x.Attributes&(FileAttributes.ReparsePoint|FileAttributes.System))==0)
              .Take(50000).OrderBy(x=>x is DirectoryInfo?0:1).ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToArray();
            return new{items=rows.Skip(job.page*50).Take(50).Select(x=>new{name=x.Name,folder=x is DirectoryInfo,
                size=x is FileInfo?((FileInfo)x).Length:0,readable=x is FileInfo&&Readable(x.Name)}).ToArray(),total=rows.Length};
        }
        if(!Readable(Path.GetFileName(path))||new FileInfo(path).Length>65536)throw new InvalidDataException();
        var bytes=File.ReadAllBytes(path);
        bool bom=bytes.Length>=3&&bytes[0]==239&&bytes[1]==187&&bytes[2]==191;
        string original=Utf8.GetString(bytes,bom?3:0,bytes.Length-(bom?3:0));
        Check(original);
        string hash=Transport.Digest(original);
        if(job.action=="read")return new{text=original,hash};
        if(job.action!="save"||job.hash!=hash||path.EndsWith(".log",StringComparison.OrdinalIgnoreCase))throw new IOException();
        Check(job.text);
        string temp=Path.Combine(Path.GetDirectoryName(path),Path.GetRandomFileName());
        using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(stream,new UTF8Encoding(bom,true)))writer.Write(job.text);
        try{
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||!bytes.SequenceEqual(File.ReadAllBytes(path)))throw new IOException();
            File.Replace(temp,path,null);
        }finally{if(File.Exists(temp))File.Delete(temp);}
        return new{hash=Transport.Digest(job.text)};
    }
    internal static void Run(string root,Uri endpoint,string token,Supervisor managed)
    {
        var json=new JavaScriptSerializer();
        byte[] empty=Utf8.GetBytes("{}"),packet=empty;
        while(true){
            try{
                var req=(HttpWebRequest)WebRequest.Create(endpoint);
                req.Method="POST";req.AllowAutoRedirect=false;req.Timeout=5000;req.ReadWriteTimeout=5000;
                req.Headers["Authorization"]="Bearer "+token;req.ContentType="application/json";req.ContentLength=packet.Length;
                using(var stream=req.GetRequestStream())stream.Write(packet,0,packet.Length);
                packet=empty;
                using(var reply=(HttpWebResponse)req.GetResponse()){
                    if(reply.StatusCode==HttpStatusCode.OK){
                        Request request;
                        using(var reader=new StreamReader(reply.GetResponseStream(),Utf8)){
                            char[] data=new char[450000];int n=reader.ReadBlock(data,0,data.Length);
                            if(n>=data.Length)throw new InvalidDataException();
                            request=json.Deserialize<Request>(new string(data,0,n));
                        }
                        object result;
                        try{result=Execute(root,request.job,managed);}
                        catch(Exception){result=new{error=true};}
                        packet=Utf8.GetBytes(json.Serialize(new{id=request.id,result}));
                        continue;
                    }
                }
            }catch(Exception){packet=empty;Thread.Sleep(3000);}
            Thread.Sleep(1800);
        }
    }
}
