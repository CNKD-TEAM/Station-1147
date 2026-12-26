// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Station.Local;

// The wire format is a whitelist. Raw files and login secrets never leave the node.
static class NativeInventory
{
    const int Limit=4194304;
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    sealed class Group {
        public int number;
        public string tag="";
        public bool panel, reservedSlot, invalid;
        public string[] rights=new string[0];
        public List<string> uids=new List<string>();
        internal readonly HashSet<string> fields=new HashSet<string>();
    }
    static byte[] Read(string path)
    {
        if(!File.Exists(path))return null;
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Link not allowed");
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(f.Length>Limit)throw new InvalidDataException("File too large");
            var bytes=new byte[f.Length];
            for(int n=0;n<bytes.Length;){
                int count=f.Read(bytes,n,bytes.Length-n);
                if(count==0)throw new EndOfStreamException();
                n+=count;
            }
            return bytes;
        }
    }
    static string Text(byte[] data){return data==null?"":Utf8.GetString(data).TrimStart('\uFEFF');}
    static void Backup(string cache,string name,byte[] admins,byte[] bans)
    {
        string dir=Path.Combine(cache,"native-backups");
        Directory.CreateDirectory(dir);
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        string path=Path.Combine(dir,name+".dpapi");
        if(File.Exists(path))return;
        using(var buffer=new MemoryStream()){
            using(var w=new BinaryWriter(buffer,Utf8,true))
                foreach(byte[] source in new[]{admins,bans}){
                    w.Write(source==null?-1:source.Length);
                    if(source!=null)w.Write(source);
                }
            var encrypted=ProtectedData.Protect(buffer.ToArray(),null,DataProtectionScope.CurrentUser);
            // Keep the staging path shorter than the final SHA256 name on .NET Framework.
            string tmp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try{
                using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    created=true;
                    file.Write(encrypted,0,encrypted.Length);file.Flush(true);
                }
                File.Move(tmp,path);
                created=false;
            }finally{
                if(created)File.Delete(tmp);
            }
        }
        foreach(var old in new DirectoryInfo(dir).GetFiles("*.dpapi").Where(f=>f.Name.Length==70&&f.FullName!=path)
            .OrderByDescending(f=>f.LastWriteTimeUtc).Skip(9))
            if(old.Name.Substring(0,64).All(Uri.IsHexDigit)&&(old.Attributes&FileAttributes.ReparsePoint)==0)old.Delete();
    }
    static string Parse(byte[] admins,byte[] bans,JavaScriptSerializer json){
        var groups=new List<Group>();
        var problems=new List<string>();
        var penalties=new List<object>();
        Group group=null;
        int index=0;
        if(admins==null)problems.Add("缺少 admins.ini");
        foreach(var raw in Text(admins).Split('\n')){
            index++;
            string line=raw.Trim();
            if(line.Length==0||line.StartsWith(";")||line.StartsWith("#")||line.StartsWith("//"))continue;
            string where="admins.ini 第 "+index+" 行";
            if(line.StartsWith("[")){
                int id;
                group=null;
                if(!line.EndsWith("]")||!int.TryParse(line.Substring(1,line.Length-2).Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out id)||id<=0){
                    problems.Add(where+"组号无效");continue;
                }
                group=new Group{number=id};groups.Add(group);continue;
            }
            int equals=line.IndexOf('=');
            if(group==null||equals<1){problems.Add(where+"格式异常");continue;}
            string key=line.Substring(0,equals).Trim().ToLowerInvariant(),value=line.Substring(equals+1).Trim();
            long uid;
            if(long.TryParse(key,NumberStyles.None,CultureInfo.InvariantCulture,out uid)&&uid>0){
                if(value!=group.number.ToString(CultureInfo.InvariantCulture))problems.Add(where+"成员引用了其他组，已跳过");
                else group.uids.Add(uid.ToString(CultureInfo.InvariantCulture));
                continue;
            }
            if(!group.fields.Add(key)){group.invalid=true;problems.Add(where+"重复字段，跳过该组");continue;}
            switch(key){
                case "tag": group.tag=value;break;
                case "apaccess": if(!bool.TryParse(value,out group.panel))group.invalid=true;break;
                case "reservedslot": if(!bool.TryParse(value,out group.reservedSlot))group.invalid=true;break;
                case "rights": group.rights=value.ToLowerInvariant().Split(',').Select(s=>s.Trim()).Where(s=>s!="").Distinct().ToArray();break;
                case "password":problems.Add(where+"含密码，已忽略密码字段");break;
                default:problems.Add(where+"未知字段，已跳过");break;
            }
        }
        if(bans==null)problems.Add("缺少 bans.ini");
        string rawBans=Text(bans).Trim();
        if(rawBans.Length!=0){
            var rows=json.DeserializeObject(rawBans) as object[];
            if(rows==null)throw new InvalidDataException();
            int n=0;
            foreach(var item in rows){
                n++;
                var row=item as Dictionary<string,object>;
                object uid,end,reason;
                long player,expires;
                if(row==null||!row.TryGetValue("uid",out uid)||!long.TryParse(Convert.ToString(uid,CultureInfo.InvariantCulture),out player)||player<=0||
                    !row.TryGetValue("unbanTime",out end)||!long.TryParse(Convert.ToString(end,CultureInfo.InvariantCulture),out expires)){
                    problems.Add("bans.ini 第 "+n+" 条缺少有效 UID 或时间");continue;
                }
                row.TryGetValue("reason",out reason);
                penalties.Add(new {uid=player.ToString(CultureInfo.InvariantCulture),until=expires.ToString(CultureInfo.InvariantCulture),reason=reason as string??""});
            }
        }
        return json.Serialize(new {groups,bans=penalties,issues=problems.Take(200).ToArray(),issueCount=problems.Count});
    }
    static string FileHash(byte[] bytes){
        using(var sha=SHA256.Create())return bytes==null?"missing":Convert.ToBase64String(sha.ComputeHash(bytes));
    }
    static string Post(Uri url,string token,string body){
        var request=(HttpWebRequest)WebRequest.Create(url);
        request.Method="POST";request.AllowAutoRedirect=false;request.Timeout=10000;request.ReadWriteTimeout=10000;
        request.Headers["Authorization"]="Bearer "+token;request.ContentType="application/json";
        var data=Utf8.GetBytes(body);
        if(data.Length>2400000)throw new InvalidDataException();
        request.ContentLength=data.Length;
        using(var output=request.GetRequestStream())output.Write(data,0,data.Length);
        using(var response=request.GetResponse())
        using(var reader=new StreamReader(response.GetResponseStream()))return reader.ReadToEnd();
    }
    public static void Run(string root,string cache,Uri url,string token){
        var json=new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=12};
        string previous=null,full=null,stamp=null,lastError=null;
        while(true){
            try{
                var admins=Read(Path.Combine(root,"admins.ini"));
                var bans=Read(Path.Combine(root,"bans.ini"));
                string local=Transport.Digest(FileHash(admins)+"|"+FileHash(bans));
                if(local!=previous){
                    string data=Parse(admins,bans,json);
                    if(admins!=null||bans!=null)Backup(cache,local,admins,bans);
                    stamp=Transport.Digest(data);
                    full=json.Serialize(new{stamp,data});
                    previous=local;
                }
                if(Post(url,token,json.Serialize(new{stamp}))=="send"){
                    Post(url,token,full);
                    Console.WriteLine("[Station] 原生管理数据已扫描，可由服主在「游戏服」预览迁移。");
                }
                lastError=null;
            }catch(Exception ex){
                var error=Node.DescribeFailure(ex);
                if(lastError!=error)Console.Error.WriteLine("[Station] 老服扫描失败，现有策略不受影响。"+error);
                lastError=error;
            }
            Thread.Sleep(30000);
        }
    }
}
