// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using static Store;
using Row=System.Collections.Generic.Dictionary<string,object?>;

static partial class InstanceDesk
{
    public static string PanelStamp(IConfiguration config,Row r){
        var id=(Guid)r["id"]!;
        var section=config.GetSection("Mcsm:"+id.ToString("N"));
        string source=Bound(config,id)?string.Join("|",section["Address"],section["DaemonId"],section["InstanceId"]):"db:"+r["panel_epoch"];
        return Digest($"{id}|{r["space"]}|{r["credential_revision"]}|{source}");
    }

    public static PluginPolicy.UpdateOffer? PanelOffer(Row r){
        if(r["game_kind"] is not "classified"||r["retired_at"]!=null)return null;
        if(r["panel_busy"] is true)return new(false,"正在执行面板更新");
        if(PluginPolicy.Latest==null||!Version.TryParse(r["plugin_version"] as string,out var current)||
           current>=Version.Parse(PluginPolicy.Latest.Version))return null;
        if(r["process_owner"] is "managed"||r["deploy_mode"] is not "mcsm"||r["issued"] is not true)
            return new(false,"仅支持已接入的插件直连服");
        if(r["center_locked"] is true||r["maintenance"] is true||r["retired_at"]!=null)
            return new(false,"锁定或维护期间暂停更新");
        if(r["restart_pending"] is true||r["rollout"] is "queued" or "paused" or "waiting_stop"||r["node_job"] is "queued" or "installing")
            return new(false,"已有其他更新或重启任务");
        if(r["plugin_online"] is true&&(r["players"] is not 0||r["round_state"] is not "waiting"))
            return new(false,"等待空服且回合处于等待开局时可一键更新");
        return new(true,"通过 MCSManager 备份并更新。运行中的空服将自动停服并恢复，已停服的实例保持停止。");
    }

    public static async Task QueuePlugin(HttpContext h,Guid id,JsonElement body,Row r,IConfiguration config,Guid owner){
        var c=(NpgsqlConnection)h.Items["connection"]!;
        var stamp=PanelStamp(config,r);
        if(r["panel_http"] is true&&(!body.TryGetProperty("allowHttp",out var consent)||consent.ValueKind!=JsonValueKind.True))
            throw new Problem(400,"请确认 HTTP 明文传输风险");
        if(Busy.ContainsKey(id)||Input.Text(body,"panelStamp",64)!=stamp||Input.Id(body,"boot")!=(Guid)r["plugin_boot"]!||
           !body.TryGetProperty("resume",out var resume)||resume.ValueKind is not (JsonValueKind.True or JsonValueKind.False)||
           resume.GetBoolean()!=(r["plugin_online"] is true))
            throw new Problem(409,"面板绑定或游戏状态已变化，请刷新");
        var job=Guid.NewGuid();
        var target=PluginPolicy.Latest!;
        var rows=await Query(c,"""
            INSERT INTO station_panel_update(server_id,job,owner_id,space,revision,binding_stamp,initial_boot,previous,target,digest,phase,detail,resume)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,'queued','等待检查实例和文件权限',@p10)
            ON CONFLICT(server_id) DO UPDATE SET job=excluded.job,owner_id=excluded.owner_id,space=excluded.space,
              revision=excluded.revision,binding_stamp=excluded.binding_stamp,initial_boot=excluded.initial_boot,previous=excluded.previous,
              target=excluded.target,digest=excluded.digest,phase=excluded.phase,detail=excluded.detail,resume=excluded.resume,
              original_hash=NULL,created=now(),changed=now(),finished=false
            WHERE station_panel_update.finished RETURNING job
            """,id,job,owner,r["space"],r["credential_revision"],stamp,r["plugin_boot"],r["plugin_version"],target.Version,target.Digest,resume.GetBoolean());
        if(rows.Count!=1)throw new Problem(409,"插件更新正在执行");
        await Audit(c,id,owner.ToString(),"owner","panel.plugin.queued",job.ToString(),"",r["plugin_version"],target.Version,h.Connection.RemoteIpAddress?.ToString());
    }

    public sealed class PanelUpdates(NpgsqlDataSource db,IConfiguration config,IServiceProvider services,ILogger<PanelUpdates> log):BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stop){
            using var timer=new PeriodicTimer(TimeSpan.FromSeconds(2));
            while(await timer.WaitForNextTickAsync(stop)){
                try{
                    List<Row> pending;
                    await using(var c=await db.OpenConnectionAsync(stop))
                        pending=await Query(c,"SELECT server_id FROM station_panel_update WHERE NOT finished ORDER BY changed LIMIT 4");
                    await Parallel.ForEachAsync(pending,new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=stop},
                        async (row,ct)=>await Run((Guid)row["server_id"]!,ct));
                }catch(Exception e) when(!stop.IsCancellationRequested){log.LogWarning("Panel update retry: {Kind}",e.GetType().Name);}
            }
        }
        async Task Run(Guid id,CancellationToken token){
            if(!Busy.TryAdd(id,0))return;
            try{
                await using var c=await db.OpenConnectionAsync(token);
                if((await Query(c,"SELECT pg_try_advisory_lock(hashtextextended(@p0::text,1147636)) AS acquired",id))[0]["acquired"] is not true)return;
                try{
                    var r=(await Query(c,"SELECT * FROM station_panel_update WHERE server_id=@p0 AND NOT finished",id)).SingleOrDefault();
                    if(r!=null)await new Installation(c,config,services,r,token).Execute();
                }finally{await Query(c,"SELECT pg_advisory_unlock(hashtextextended(@p0::text,1147636))",id);}
            }finally{Busy.TryRemove(id,out _);}
        }
    }

    sealed class Installation(NpgsqlConnection c,IConfiguration config,IServiceProvider services,Row job,CancellationToken token)
    {
        const string Dll="Station.Game.Classified.dll";
        readonly Guid id=(Guid)job["server_id"]!;
        readonly string prefix="station-"+((Guid)job["job"]!).ToString("N");
        string Backup=>prefix+".bak";
        string Stage=>prefix+".pending";
        Binding panel=null!;
        string Phase=>(string)job["phase"]!;
        bool Resume=>job["resume"] is true;
        static Problem Stop(string message)=>new(409,message);
        async Task Mark(string phase,string detail,bool done=false){
            await using var tx=await c.BeginTransactionAsync();
            if((await Query(c,"""
                UPDATE station_panel_update SET phase=@p1,detail=@p2,finished=@p3,changed=now(),original_hash=@p4
                WHERE job=@p0 AND NOT finished RETURNING job
                """,job["job"],phase,detail,done,job["original_hash"])).Count!=1)throw Stop("更新任务已变化");
            await Audit(c,id,job["owner_id"]!.ToString()!,"owner","panel.plugin."+phase,job["job"]!.ToString()!,detail,job["previous"],job["target"],null);
            await tx.CommitAsync();
            job["phase"]=phase;
        }

        async Task<Row> Check(){
            token.ThrowIfCancellationRequested();
            var r=(await Query(c,"""
                SELECT s.id,s.credential_revision,ws.workspace_id AS space,p.xmin::text AS panel_epoch,
                  p.endpoint,p.daemon,p.instance,p.protected_key,n.token_hash,l.boot,l.plugin_version,
                  coalesce(l.seen>now()-interval '15 seconds',false) AS fresh,
                  jsonb_array_length(l.roster) AS players,l.game_state->>'round' AS round
                FROM station_server s JOIN station_workspace_server ws ON ws.server_id=s.id
                JOIN station_workspace w ON w.id=ws.workspace_id JOIN station_account a ON a.id=w.owner_id AND a.disabled_at IS NULL
                JOIN station_workspace_login u ON u.id=w.owner_id AND u.owner_enabled
                JOIN station_node_credential n ON n.server_id=s.id
                LEFT JOIN station_panel_binding p ON p.server_id=s.id AND p.workspace_id=w.id AND p.revision=s.credential_revision
                LEFT JOIN station_live l ON l.server_id=s.id
                WHERE s.id=@p0 AND w.owner_id=@p1 AND w.id=@p2 AND s.credential_revision=@p3 AND s.deploy_mode='mcsm'
                  AND s.retired_at IS NULL AND NOT s.center_locked AND NOT s.maintenance AND NOT s.restart_pending
                  AND s.process_owner IS DISTINCT FROM 'managed'
                """,id,job["owner_id"],job["space"],job["revision"])).SingleOrDefault();
            if(r==null||!Equals(job["binding_stamp"],PanelStamp(config,r)))throw Stop("绑定、权限或维护状态变化，请检查实例");
            return r;
        }

        Binding Load(Row r){
            var preset=Resolve(config,id);
            if(preset!=null)return preset;
            if(Bound(config,id)||r["endpoint"] is not string ep)throw Stop("请重新绑定面板");
            var daemon=(string)r["daemon"]!;var instance=(string)r["instance"]!;
            var key=services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector($"panel-v1|{id}|{job["space"]}|{job["revision"]}|{ep}|{daemon}|{instance}")
                .Unprotect((string)r["protected_key"]!);
            return new(new Uri(ep),daemon,instance,key,true);
        }

        async Task<(int status,string stamp)> State(){
            var state=await Call(panel,"instance");
            if(!string.Equals(Field(state,"instanceUuid"),panel.Instance,StringComparison.OrdinalIgnoreCase))
                throw Stop("返回的实例 ID 不匹配");
            return (state.GetProperty("status").GetInt32(),state.GetProperty("started").GetRawText());
        }
        async Task WaitForStop(){
            for(int i=0;i<30;i++){
                await Task.Delay(1500,token);
                if((await State()).status==0)return;
            }
            throw Stop("停服超时，未强制结束进程");
        }
        async Task CheckEmpty(){
            var r=await Check();
            if(!Equals(r["boot"],job["initial_boot"])||!Equals(r["plugin_version"],job["previous"])||
                (Resume?(r["fresh"] is not true||r["players"] is not 0||r["round"] is not "waiting"):r["fresh"] is true))
                throw Stop("在线人数、回合或版本已变化，取消更新");
        }
        async Task ConfirmStopped(){
            await Check();
            if((await State()).status!=0)throw Stop("未确认停服，未继续替换文件");
        }

        const string DirectoryPath="/Station/Backups/";
        const string LivePath="/Plugins/"+Dll;
        async Task<bool> Exists(string path){
            int slash=path.LastIndexOf('/');
            var name=path[(slash+1)..];
            var d=await Call(panel,"files/list",null,"&target="+Uri.EscapeDataString(path[..slash])+"&page=0&page_size=100&file_name="+Uri.EscapeDataString(name));
            if(d.GetProperty("items").EnumerateArray().Any(i=>Field(i,"name")==name))return true;
            if(d.GetProperty("total").GetInt32()>100)throw Stop("目录过大，无法确认文件状态");
            return false;
        }

        async Task<Uri> Ticket(string file,bool upload=false){
            var d=await Call(panel,upload?"files/upload":"files/download",null,
                (upload?"&upload_dir=":"&file_name=")+Uri.EscapeDataString(file),HttpMethod.Post);
            var addr=Field(d,"addr",512);
            if(d.TryGetProperty("remoteMappings",out var maps)&&maps.ValueKind==JsonValueKind.Array)
                foreach(var m in maps.EnumerateArray()){
                    var from=m.GetProperty("from");var to=m.GetProperty("to");
                    if(Field(from,"addr")==panel.Address.Host+":"+panel.Address.Port&&Field(from,"prefix").Trim('/')==""){
                        addr=Field(to,"addr")+Field(to,"prefix");break;
                    }
                }
            var password=Field(d,"password",2048);
            if(addr.StartsWith("ws://"))addr="http://"+addr[5..];
            if(addr.StartsWith("wss://"))addr="https://"+addr[6..];
            if(!addr.Contains("://"))addr=panel.Address.Scheme+"://"+addr;
            if(!Uri.TryCreate(addr,UriKind.Absolute,out var url)||url.UserInfo!=""||url.Query!=""||url.Fragment!=""||
               url.Scheme is not ("http" or "https")||panel.Address.Scheme=="https"&&url.Scheme!="https"||
               url.IsLoopback&&panel.Public||!Regex.IsMatch(password,@"\A[a-zA-Z0-9_.=-]{8,2048}\z")||
               !Regex.IsMatch(url.AbsolutePath,@"\A[/_a-zA-Z0-9.-]+\z"))
                throw Stop("面板返回的文件节点地址不可用，请核对公网映射和协议");
            return new Uri(url.AbsoluteUri.TrimEnd('/')+(upload?"/upload/"+password+"?overwrite=false":
                "/download/"+password+"/"+Uri.EscapeDataString(Path.GetFileName(file))));
        }
        HttpClient Transport=>panel.Public?External:Client;
        async Task<string> Hash(string path){
            using var response=await Transport.GetAsync(await Ticket(path),token);
            if(!response.IsSuccessStatusCode)throw Stop("无法下载校验，请检查节点地址和文件权限");
            var bytes=await response.Content.ReadAsByteArrayAsync(token);
            if(bytes.Length<2||bytes[0]!='M'||bytes[1]!='Z')throw Stop("文件节点返回的内容不是有效的插件");
            return Convert.ToHexString(SHA256.HashData(bytes));
        }
        async Task Upload(byte[] bytes){
            if(!await Exists("/Station/Backups"))
                await Call(panel,"files/mkdir",new{target="/Station/Backups"},"",HttpMethod.Post);
            using var form=new MultipartFormDataContent();
            var part=new ByteArrayContent(bytes);
            part.Headers.ContentType=new("application/octet-stream");
            form.Add(part,"file",Stage);
            using var response=await Transport.PostAsync(await Ticket(DirectoryPath,true),form,token);
            if(!response.IsSuccessStatusCode||await Hash(DirectoryPath+Stage)!=job["digest"] as string)
                throw Stop("新版上传或回读校验失败，未替换原插件");
        }
        async Task Move(string from,string to){
            await ConfirmStopped();
            await Call(panel,"files/move",new{targets=new[]{new[]{from,to}}});
        }
        async Task VerifyInstallation(){
            var current=await Check();
            // Internal check only. Never return the direct credential to the browser or audit log.
            var text=(await Call(panel,"files/",new{target="/Station/direct.txt"})).GetString()??"";
            var lines=text.Replace("\r","").Split('\n');
            if(lines.Length<3||!Guid.TryParse(lines[1].Trim(),out var found)||found!=id||
               !Equals(Digest(lines[2].Trim()),current["token_hash"]))
                throw Stop("该面板实例与逻辑服不匹配，请检查绑定和直连配置");
        }
        async Task<bool> Verified(string version,Guid previous){
            var r=await Check();
            return r["fresh"] is true && r["boot"] is Guid boot && boot!=previous && Equals(r["plugin_version"],version)
                && r["round"] is "waiting" or "started";
        }
        async Task Launch(string version,Guid previous){
            await ConfirmStopped();
            await Call(panel,"protected_instance/open");
            for(int i=0;i<60;i++){
                await Task.Delay(2000,token);
                if(await Verified(version,previous)&&(await State()).status==3)return;
                if(i==5&&(await State()).status==0)throw Stop("实例启动失败");
            }
            throw Stop("启动后未收到预期版本和新游戏心跳");
        }
        async Task Install(){
            var bytes=PluginPolicy.VerifiedBytes((string)job["digest"]!);
            if(DateTime.UtcNow-(DateTime)job["created"]!>TimeSpan.FromMinutes(3))throw Stop("等待时间过长，请重新确认更新");
            await Mark("checking","正在核对实例、文件和游戏状态");
            var original=await State();
            if(original.status!=(Resume?3:0))throw Stop("面板进程和游戏心跳不一致，请刷新后重试");
            await CheckEmpty();
            await VerifyInstallation();
            job["original_hash"]=await Hash(LivePath);
            if(Equals(job["original_hash"],job["digest"]))throw Stop("磁盘上已是新版，请核对游戏重启和心跳");
            await Upload(bytes);
            // Verify move permission while the original is still in use.
            await Call(panel,"files/move",new{targets=new[]{new[]{DirectoryPath+Stage,DirectoryPath+Stage+".ready"}}});
            if(!Equals(await Hash(DirectoryPath+Stage+".ready"),job["digest"]))throw Stop("临时文件校验失败");
            if(await State()!=original)throw Stop("面板实例已变化，未停服");
            await CheckEmpty();
            if(Resume){
                await Mark("stopping","已校验新版，正在等待空服安全停止");
                await CheckEmpty();
                await Call(panel,"protected_instance/stop");
                await WaitForStop();
            }
            await ConfirmStopped();
            if(!Equals(await Hash(LivePath),job["original_hash"]))throw Stop("停服前后插件发生变化，已取消替换");
            await Mark("swapping","正在备份旧版并校验替换结果");
            if(await Exists(LivePath+".previous"))
                await Move(LivePath+".previous",DirectoryPath+prefix+".legacy");
            await Move(LivePath,DirectoryPath+Backup);
            if(!Equals(await Hash(DirectoryPath+Backup),job["original_hash"]))throw Stop("旧版备份校验失败");
            await Move(DirectoryPath+Stage+".ready",LivePath);
            if(!Equals(await Hash(LivePath),job["digest"]))throw Stop("插件替换后校验失败");
            if(Resume){
                await Mark("starting","已替换，正在等待新版启动和游戏心跳");
                await Launch((string)job["target"]!,(Guid)job["initial_boot"]!);
            }
            await Mark("done",Resume?"更新完成，已确认新进程、版本与游戏心跳":"更新完成，已校验文件并保持停服。下次开服后核对版本。",true);
        }

        async Task Restore(string reason){
            if(Phase is "queued" or "checking"){
                await Mark("failed",reason+"。未替换游戏插件。",true);return;
            }
            if(Phase=="starting"&&await Verified((string)job["target"]!,(Guid)job["initial_boot"]!)&&(await State()).status==3){
                await Mark("done","已确认新版本和游戏心跳",true);return;
            }
            var snapshot=await Check();
            var state=await State();
            if(state.status==1){await WaitForStop();state=await State();}
            if(state.status==3&&Phase=="stopping"){
                await Mark("failed","未能停服，原插件未变更，请检查面板进程",true);return;
            }
            if(state.status==3&&Phase is "starting" or "recovering"){
                if(snapshot["fresh"] is true&&(snapshot["players"] is not 0||snapshot["round"] is "started"))
                    throw Stop("游戏有玩家或回合进行中，未自动停服回滚");
                if(Equals(snapshot["plugin_version"],job["previous"])&&snapshot["fresh"] is true&&
                   !Equals(snapshot["boot"],job["initial_boot"])&&Equals(await Hash(LivePath),job["original_hash"])){
                    await Mark("restored","已恢复旧版并确认心跳",true);return;
                }
                await Call(panel,"protected_instance/stop");
                await WaitForStop();
            }
            await ConfirmStopped();
            await Mark("recovering","正在还原之前的插件和运行状态");
            bool present=await Exists(LivePath);
            var current=present?await Hash(LivePath):null;
            if(!Equals(current,job["original_hash"])){
                if(!Equals(await Hash(DirectoryPath+Backup),job["original_hash"]))throw Stop("无法确认备份完整性");
                if(present){
                    if(!Equals(current,job["digest"]))throw Stop("发现其他版本，未覆盖");
                    await Move(LivePath,DirectoryPath+prefix+".failed");
                }
                await Move(DirectoryPath+Backup,LivePath);
                if(!Equals(await Hash(LivePath),job["original_hash"]))throw Stop("旧版回读校验失败");
            }
            if(Resume)await Launch((string)job["previous"]!, (Guid)snapshot["boot"]!);
            await Mark("restored",reason+(Resume?"。已恢复旧版并确认心跳。":"。已恢复旧版并保持停服。"),true);
        }

        public async Task Execute(){
            string reason="更新中断";
            try{
                panel=Load(await Check());
                if(Phase=="queued"){await Install();return;}
            }catch(Exception e) when(!token.IsCancellationRequested){
                reason=e is Problem?e.Message:"无法确认面板操作结果，请核对节点连接和文件权限";
            }
            token.ThrowIfCancellationRequested();
            try{await Restore(reason);}
            catch(Exception e) when(!token.IsCancellationRequested){
                await Mark("attention",(e is Problem?e.Message:"自动恢复未确认")+"。请检查面板进程和 Station/Backups/"+Backup,true);
            }
        }
    }
}
