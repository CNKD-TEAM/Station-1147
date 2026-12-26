// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Station.Local;

sealed class EventSpool
{
    readonly string folder;
    readonly Uri endpoint;
    readonly string token;
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly object gate=new object();
    const int MaxFiles=4096;

    public EventSpool(string directory,Uri url,string key)
    {
        folder=Directory.CreateDirectory(Path.Combine(directory,"game-events")).FullName;
        endpoint=url;token=key;
    }

    public string Persist(Guid boot,string telemetry)
    {
        var events=new StringBuilder();
        var other=new StringBuilder();
        foreach(string line in telemetry.Split(new [] {'\n'},StringSplitOptions.RemoveEmptyEntries))
        {
            if(line.StartsWith("E\t",StringComparison.Ordinal))events.AppendLine(line);
            else other.Append(line).Append('\n');
        }
        if(events.Length==0)return telemetry;
        string raw=events.ToString().Replace("\r","");
        if(raw.Length>12000)throw new InvalidDataException("Game event batch too large");
        string key=Transport.Digest(raw).Substring(0,32);
        lock(gate)
        {
            string name=Path.Combine(folder,boot.ToString("N")+"-"+key+".event");
            if(!File.Exists(name))
            {
                int count=0;
                foreach(var _ in Directory.EnumerateFiles(folder,"*.event"))
                    if(++count>=MaxFiles)throw new IOException("Game event spool full");
                var bytes=Encoding.UTF8.GetBytes(json.Serialize(new { boot=boot.ToString("D"),events=raw }));
                string temp=name+".writing";
                using(var file=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None))
                {
                    file.Write(bytes,0,bytes.Length);
                    file.Flush(true);
                }
                File.Move(temp,name);
            }
        }
        return other.ToString();
    }

    public void Run()
    {
        while(true)
        {
            try
            {
                string[] batch=Directory.EnumerateFiles(folder,"*.event")
                    .Select(path=>new FileInfo(path)).OrderBy(f=>f.CreationTimeUtc).Take(16).Select(f=>f.FullName).ToArray();
                foreach(string path in batch)
                {
                    var data=File.ReadAllBytes(path);
                    var request=(HttpWebRequest)WebRequest.Create(endpoint);
                    request.Method="POST";request.Timeout=4500;request.ReadWriteTimeout=4500;request.AllowAutoRedirect=false;
                    request.ContentType="application/json";request.Headers["Authorization"]="Bearer "+token;request.ContentLength=data.Length;
                    try
                    {
                        using(var stream=request.GetRequestStream())stream.Write(data,0,data.Length);
                        using(var response=request.GetResponse()) { }
                        lock(gate)File.Delete(path);
                    }
                    catch(WebException e)
                    {
                        using(var response=e.Response as HttpWebResponse)
                        {
                            if(response==null||response.StatusCode!=HttpStatusCode.BadRequest)throw;
                            // Invalid or expired records are retained for inspection outside the retry queue.
                            lock(gate)File.Move(path,path+".rejected");
                            Console.Error.WriteLine("Game event batch rejected; preserved in node spool.");
                        }
                    }
                }
            }
            catch(Exception e){Console.Error.WriteLine("Game event spool: "+e.GetType().Name);}
            Thread.Sleep(2500);
        }
    }
}
