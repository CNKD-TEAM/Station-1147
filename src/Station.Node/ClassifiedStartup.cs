// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;
using Station.Local;

// Only tracks a new launch by this supervisor. Never arm for a recovered game.
sealed class ClassifiedStartup
{
    public string Arguments { get; private set; }
    readonly string log;
    readonly int port;
    Guid boot;
    DateTime started,lastEmpty,firstEmpty,lastProbe;
    volatile bool armed;
    bool dnsFixed;
    public bool Ready {get;private set;}
    public void RetryAfter(DateTime next){nextDns=next;}
    DateTime nextDns;
    readonly object sync=new object();
    readonly System.Collections.Generic.HashSet<string> pending=new System.Collections.Generic.HashSet<string>();
    internal ClassifiedStartup(string log,int port,string args)
    {
        this.log=log;this.port=port;Arguments=args;
    }

    public static ClassifiedStartup Create(string exe,string args)
    {
        int port;
        if(!string.Equals(Path.GetFileName(exe),"SCP Classified Site.exe",StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(Environment.GetEnvironmentVariable("STATION_GAME_PORT"),out port)||port<1||port>65535)return null;
        var folder=Path.Combine(Path.GetDirectoryName(exe),"Logs");
        var log=Path.Combine(folder,"Station-Startup.log");
        try{
            if(!Directory.Exists(folder))Directory.CreateDirectory(folder);
            if(!Safe(log))return null;
        }catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
        if(args.Trim()=="-batchmode -nographics")args+=@" -logFile Logs\Station-Startup.log";
        if(!args.Trim().Equals(@"-batchmode -nographics -logFile Logs\Station-Startup.log",StringComparison.OrdinalIgnoreCase))return null;
        return new ClassifiedStartup(log,port,args);
    }
    static bool Safe(string file)
    {
        return (File.GetAttributes(Path.GetDirectoryName(file))&FileAttributes.ReparsePoint)==0 &&
            (!File.Exists(file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)==0);
    }
    public void Begin(DateTime start)
    {
        lock(sync){
            started=start;boot=Guid.Empty;lastEmpty=firstEmpty=lastProbe=DateTime.MinValue;armed=true;
            Ready=dnsFixed=false;nextDns=start.AddSeconds(8);pending.Clear();
        }
    }
    public void Disarm(){armed=false;lock(sync)pending.Clear();}
    public string[] TakeNames(out DateTime launch)
    {
        lock(sync){
            launch=started;
            var names=new string[pending.Count];pending.CopyTo(names);pending.Clear();return names;
        }
    }
    public void Repaired(DateTime launch){if(launch==started&&armed)dnsFixed=true;}
    public bool Current(DateTime launch){lock(sync)return armed && launch==started;}
    internal static string FailedName(string line)
    {
        const string marker="Curl error 6: Could not resolve host: ";
        if(!line.StartsWith(marker,StringComparison.Ordinal))return null;
        string name=line.Substring(marker.Length).Trim().ToLowerInvariant();
        return GameHosts.Allowed(name)?name:null;
    }
    public void Observe(Guid id,string data,DateTime now)
    {
        if(!armed || id==Guid.Empty)return;
        bool empty=false;
        foreach(var raw in data.Split('\n')){
            var line=raw.TrimEnd('\r');
            if(line.StartsWith("P\t",StringComparison.Ordinal) || line=="S\tround\twaiting" || line=="S\tround\tstarted"){
                Ready=true;Disarm();return;
            }
            if(line=="S\tround\tunavailable")empty=true;
        }
        if(!empty)return;
        if(boot!=id || now<lastEmpty || now-lastEmpty>TimeSpan.FromSeconds(10))firstEmpty=now;
        boot=id;lastEmpty=now;
    }

    internal string ReadLaunch(DateTime now)
    {
        var info=new FileInfo(log);
        if(!info.Exists || !Safe(log) || info.Length>512*1024 || info.LastWriteTimeUtc<started || info.LastWriteTimeUtc>now)return "";
        using(var f=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            byte[] bytes=new byte[info.Length];int offset=0;
            while(offset<bytes.Length){
                int read=f.Read(bytes,offset,bytes.Length-offset);
                if(read==0)return "";
                offset+=read;
            }
            if(f.ReadByte()!=-1)return "";
            return Encoding.UTF8.GetString(bytes);
        }
    }
    public bool Failed(DateTime now)
    {
        if(!armed || now<nextDns || now-lastProbe<TimeSpan.FromSeconds(4))return false;
        if(now-started>TimeSpan.FromMinutes(30)){Disarm();return false;}
        lastProbe=now;
        if(now<lastEmpty || now-lastEmpty>TimeSpan.FromSeconds(7))return false;
        try{
            var text=ReadLaunch(now);
            if(text.Contains("Server listening on port")||text.Contains("Game round manager available")||
                text.Contains("Created server with SessionId")){Disarm();return false;}
            if(!text.Contains("Resolving master server host"))return false;
            if(now-started<TimeSpan.FromSeconds(90)){
                lock(sync)foreach(var line in text.Split('\n')){
                    string name=FailedName(line);
                    if(name!=null)pending.Add(name);
                }
                nextDns=now.AddSeconds(25);
                return false;
            }
            if(lastEmpty-firstEmpty<TimeSpan.FromSeconds(15) ||
               (!dnsFixed && !text.Contains("<title>alobgames.com | 504: Gateway time-out</title>")))return false;
            foreach(var endpoint in IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners())
                if(endpoint.Port==port){Disarm();return false;}
            return true;
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
        catch(NetworkInformationException){return false;}
    }
}
