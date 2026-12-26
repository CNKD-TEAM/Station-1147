// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Collections.Generic;
using Station.Local;

sealed class ClassifiedResolution
{
    readonly ClassifiedStartup startup;
    readonly Action<DateTime> repaired;
    readonly string hosts;
    static readonly Encoding Bytes=Encoding.GetEncoding(28591);
    const string Marker=" # Station-Classified";
    const string Legacy=Marker+"-until=";
    Dictionary<string,string> answers=new Dictionary<string,string>();
    public string Revision {get;private set;}="initial";
    public ClassifiedResolution(ClassifiedStartup startup,Action<DateTime> repaired,string path)
    {
        this.startup=startup;this.repaired=repaired;hosts=path;
    }
    internal static bool Valid(string address)
    {
        IPAddress ip;
        return IPAddress.TryParse(address,out ip)&&ip.ToString()==address&&GameHosts.PublicAddress(ip);
    }

    // Only exact Station lines may be migrated or replaced. Manual aliases take priority.
    internal static string Edit(string original,string name,string address,bool create)
    {
        if(!GameHosts.Allowed(name)||!Valid(address)||original.IndexOf('\0')>=0)return original;
        var result=new StringBuilder();
        bool manual=false,managed=false;
        for(int pos=0;pos<original.Length;){
            int end=original.IndexOf('\n',pos);
            int next=end<0?original.Length:end+1;
            string raw=original.Substring(pos,next-pos);pos=next;
            string line=raw.TrimEnd('\r','\n');
            var fields=line.Split('#')[0].Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
            if(fields.Length==2 && Valid(fields[0]) && fields[1]==name){
                string prefix=fields[0]+"\t"+name;
                long unused;
                if(line==prefix+Marker || line.StartsWith(prefix+Legacy,StringComparison.Ordinal) &&
                    long.TryParse(line.Substring(prefix.Length+Legacy.Length),out unused)){
                    managed=true;continue;
                }
            }
            if(fields.Skip(1).Any(v=>string.Equals(v.TrimEnd('.'),name,StringComparison.OrdinalIgnoreCase)))manual=true;
            result.Append(raw);
        }
        if(!manual&&(managed||create)){
            if(result.Length>0&&result[result.Length-1]!='\n')result.Append("\r\n");
            result.Append(address).Append('\t').Append(name).Append(Marker).Append("\r\n");
        }
        return result.ToString();
    }

    internal static bool Update(string path,Dictionary<string,string> map,string[] failed)
    {
        var info=new FileInfo(path);
        if(!info.Exists || info.Length>1024*1024 || (info.Attributes&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("hosts 文件不可用");
        using(var f=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)){
            if(f.Length>1024*1024)throw new InvalidDataException();
            byte[] bytes=new byte[f.Length];
            for(int pos=0;pos<bytes.Length;){
                int n=f.Read(bytes,pos,bytes.Length-pos);if(n==0)throw new EndOfStreamException();pos+=n;
            }
            string original=Bytes.GetString(bytes),changed=original;
            if(original.IndexOf('\0')>=0)throw new InvalidDataException("hosts 编码不支持");
            foreach(var item in map)changed=Edit(changed,item.Key,item.Value,failed.Contains(item.Key));
            if(original==changed)return false;
            var updated=Bytes.GetBytes(changed);
            int same=0;
            while(same<bytes.Length && same<updated.Length && bytes[same]==updated[same])same++;
            try{
                f.Position=same;f.Write(updated,same,updated.Length-same);f.SetLength(updated.Length);f.Flush(true);
            }catch(IOException){
                f.Position=same;f.Write(bytes,same,bytes.Length-same);f.SetLength(bytes.Length);f.Flush(true);throw;
            }
            Console.WriteLine("[Station] 已同步中心游戏域名，保留手动配置。");
            return failed.Any(n=>map.ContainsKey(n)&&changed.Contains(map[n]+"\t"+n+Marker+"\r\n"));
        }
    }

    // Runs on the existing authenticated HTTPS policy channel. No node DNS polling or local TTL.
    public void Receive(string revision,string wire)
    {
        if(string.IsNullOrEmpty(revision))return;
        bool changed=revision!=Revision;
        var next=answers;
        if(changed){
            Guid id;
            if(!Guid.TryParseExact(revision,"N",out id)||string.IsNullOrEmpty(wire)||wire.Length>512)
                throw new InvalidDataException();
            next=new Dictionary<string,string>();
            foreach(var pair in wire.Split(';')){
                var fields=pair.Split('=');
                if(fields.Length!=2||!GameHosts.Allowed(fields[0])||!Valid(fields[1])||next.ContainsKey(fields[0]))
                    throw new InvalidDataException();
                next.Add(fields[0],fields[1]);
            }
        }
        if(next.Count==0)return;
        DateTime launch;
        var failed=startup.TakeNames(out launch);
        if(failed.Length>0&&!startup.Current(launch))failed=Array.Empty<string>();
        if(!changed&&failed.Length==0)return;
        if(Update(hosts,next,failed))repaired(launch);
        if(changed){answers=next;Revision=revision;}
    }
}
