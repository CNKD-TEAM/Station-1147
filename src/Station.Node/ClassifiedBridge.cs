// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Station.Local;

sealed class ClassifiedBridge
{
    readonly string directory;
    readonly string policy, receipt, confirmed;
    readonly Func<string> snapshot;
    readonly EventSpool spool;
    readonly Action<Guid,string,string,string> acknowledge;
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

    public ClassifiedBridge(string root, string gameSid, Func<string> readSnapshot, EventSpool eventSpool,
        Action<Guid,string,string,string> send)
    {
        string resolved=Path.GetFullPath(root);
        if(!File.Exists(Path.Combine(resolved,"SCP Classified Site.exe"))||
           !Directory.Exists(Path.Combine(resolved,"SCP Classified Site_Data")))
            throw new InvalidDataException("Classified game root unavailable");
        directory=Path.Combine(resolved,"StationBridge");
        for(var parent=new DirectoryInfo(resolved);parent!=null;parent=parent.Parent)
            if((parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Game root crosses a reparse point");
        var permissions=new DirectorySecurity();
        permissions.SetAccessRuleProtection(true,false);
        var inheritance=InheritanceFlags.ObjectInherit|InheritanceFlags.ContainerInherit;
        var identity=WindowsIdentity.GetCurrent().User;
        var game=new SecurityIdentifier(gameSid);
        permissions.AddAccessRule(new FileSystemAccessRule(identity,FileSystemRights.FullControl,inheritance,PropagationFlags.None,AccessControlType.Allow));
        if(identity!=game)permissions.AddAccessRule(new FileSystemAccessRule(game,FileSystemRights.Modify,inheritance,PropagationFlags.None,AccessControlType.Allow));
        Directory.CreateDirectory(directory,permissions);
        if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)throw new IOException("Game bridge is a reparse point");
        Directory.SetAccessControl(directory,permissions);
        policy=Path.Combine(directory,"policy.txt");receipt=Path.Combine(directory,"receipt.txt");confirmed=Path.Combine(directory,"confirmed.txt");
        foreach(string file in new [] {policy,receipt,confirmed})
        {
            if(!File.Exists(file))continue;
            FileInfo info=SafeInfo(file);
            if(info!=null)File.Delete(file);
        }
        snapshot=readSnapshot;spool=eventSpool;acknowledge=send;
    }

    public void Run()
    {
        Guid lastBoot=Guid.Empty;
        long lastPacket=0;
        string digest=null;
        DateTime start=DateTime.UtcNow;
        DateTime lastHeartbeat=start, nextWarning=start.AddSeconds(30),nextError=start;
        string lastState=null;
        Console.WriteLine("[Station] 等待游戏插件心跳。请确认插件位于本服 Plugins 目录。");
        while(true)
        {
            try
            {
                var data=snapshot();
                if(data!=null)
                {
                    string next=Transport.Digest(data);
                    if(digest!=next){Write(policy,next+"\n"+data+"station-file-end\n");digest=next;}
                    var info=SafeInfo(receipt);
                    if(info!=null&&info.Length<=100000&&info.LastWriteTimeUtc>=start.AddSeconds(-2))
                    {
                        var text=RetrySharing(()=>File.ReadAllText(info.FullName,Utf8));
                        int marker=text.IndexOf("\nstation-file-end\n",StringComparison.Ordinal);
                        if(marker>0)
                        {
                            string[] fields=text.Substring(0,marker).Split(' ');
                            Guid boot;long through;long packet;
                            if(fields.Length==5&&Guid.TryParse(fields[0],out boot)&&fields[1]==digest&&
                               long.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out through)&&
                               long.TryParse(fields[3],NumberStyles.None,CultureInfo.InvariantCulture,out packet)&&packet>0&&
                               (lastBoot!=boot||packet>lastPacket))
                            {
                                string live=Utf8.GetString(Convert.FromBase64String(fields[4]));
                                string metadata=spool.Persist(boot,live);
                                lastHeartbeat=DateTime.UtcNow;
                                nextWarning=lastHeartbeat.AddSeconds(30);
                                string state=WorldState(metadata);
                                if(lastBoot!=boot||lastState!=state){
                                    Console.WriteLine("[Station] "+state);
                                    lastState=state;
                                }
                                Write(confirmed,boot.ToString("D")+" "+through.ToString(CultureInfo.InvariantCulture));
                                lastBoot=boot;lastPacket=packet;
                                acknowledge(boot,digest,"",Convert.ToBase64String(Utf8.GetBytes(metadata)));
                                if(nextError!=start){
                                    Console.WriteLine("[Station] 心跳上报已恢复。");
                                    nextError=start;
                                }
                            }
                        }
                    }
                }
            }
            catch(Exception e){
                if(DateTime.UtcNow>=nextError){
                    Console.Error.WriteLine("[Station] 插件通信或心跳上报失败，正在重试。"+Node.DescribeFailure(e));
                    nextError=DateTime.UtcNow.AddSeconds(30);
                }
            }
            if(DateTime.UtcNow>=nextWarning){
                Console.WriteLine("[Station] 已有 "+(int)(DateTime.UtcNow-lastHeartbeat).TotalSeconds+" 秒未收到插件心跳。请检查游戏进程、Plugins 下的 DLL 和游戏目录。");
                nextWarning=DateTime.UtcNow.AddMinutes(2);
                lastState=null;
            }
            Thread.Sleep(450);
        }
    }

    internal static string WorldState(string metadata)
    {
        int end=metadata.IndexOf('\n');
        string[] header=(end<0?metadata:metadata.Substring(0,end)).Split('\t');
        Version build;
        string prefix=header.Length>=5&&Version.TryParse(header[4],out build)?"插件 v"+build+" 已连接。":"插件已连接。";
        foreach(string line in metadata.Split('\n')){
            switch(line.TrimEnd('\r')){
                case "S\tround\twaiting":return prefix+"游戏已就绪，等待开局。";
                case "S\tround\tstarted":return prefix+"游戏回合进行中。";
                case "S\tround\tunavailable":return prefix+"等待回合管理器。若长时间未就绪，请检查启动日志中的 UDP 监听、域名解析和主服务器连接。";
            }
        }
        return prefix+"尚未收到可识别的回合状态。";
    }

    public static FileStream LockRoot(string root)
    {
        string resolved=Path.GetFullPath(root);
        if(!File.Exists(Path.Combine(resolved,"SCP Classified Site.exe"))||
           !Directory.Exists(Path.Combine(resolved,"SCP Classified Site_Data")))
            throw new InvalidDataException("Classified game root unavailable");
        for(var parent=new DirectoryInfo(resolved);parent!=null;parent=parent.Parent)
            if((parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Game root crosses a reparse point");
        string file=Path.Combine(resolved,".station-root.lock");
        SafeInfo(file);
        return new FileStream(file,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
    static FileInfo SafeInfo(string path)
    {
        var info=new FileInfo(path);
        if(!info.Exists)return null;
        if((info.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Game bridge file is a reparse point");
        return info;
    }

    // The plugin may still hold the previous file. Only retry transient Windows locks.
    internal static T RetrySharing<T>(Func<T> operation)
    {
        for(int attempt=0;;attempt++){
            try{return operation();}
            catch(IOException e) when(attempt<3&&((e.HResult&65535)==32||(e.HResult&65535)==33)){
                Thread.Sleep(15<<attempt);
            }
        }
    }

    static void Write(string path,string content)
    {
        string temp=path+".pending";
        SafeInfo(temp);
        File.WriteAllText(temp,content,Utf8);
        RetrySharing(()=>{
            SafeInfo(temp);
            if(SafeInfo(path)!=null)File.Replace(temp,path,null);
            else File.Move(temp,path);
            return true;
        });
    }
}

