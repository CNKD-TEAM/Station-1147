// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Npgsql;
using Station.Local;
using static Store;

// The deployment directory is trusted by the operator. No HTTP input supplies executable bytes.
static class PluginPolicy
{
    public static ReleaseManifest? Latest {get;private set;}
    static byte[] content=[];
    internal static byte[] VerifiedBytes(string digest){
        if(Latest==null||Latest.Digest!=digest||ReleaseManifest.Hash(content)!=digest)
            throw new Problem(409,"签名插件版本已变化，请刷新");
        return content;
    }
    public static byte[] Certificate {get;private set;}=[];
    public static void Load(IConfiguration config)
    {
        var dir=config["Workspace:DeploymentDirectory"];
        if(string.IsNullOrWhiteSpace(dir))return;
        try{
            var path=Path.Combine(dir,"Station.Game.Classified.dll");
            var certPath=Environment.GetEnvironmentVariable("STATION_RELEASE_PUBLIC_CERT")??Path.Combine(dir,"release.cer");
            if(!File.Exists(path+".sig")||!File.Exists(certPath))return;
            using var cert=X509CertificateLoader.LoadCertificateFromFile(certPath);
            var name=System.Reflection.AssemblyName.GetAssemblyName(path);
            var v=name.Version!;
            if(name.Name!="Station.Game.Classified"||v.Revision!=0||new FileInfo(path).Length>ReleaseManifest.MaxBytes)
                throw new InvalidDataException();
            content=File.ReadAllBytes(path);
            var manifest=new ReleaseManifest{Game="classified",Version=v.ToString(3),Length=content.Length,
                Digest=ReleaseManifest.Hash(content),Signature=File.ReadAllText(path+".sig").Trim()};
            if(!manifest.Verify(cert,content))throw new InvalidDataException();
            Certificate=cert.RawData;
            Latest=manifest;
        }catch(Exception e){Console.Error.WriteLine("Signed Classified update unavailable: "+e.GetType().Name);}
    }
    static Version? Parse(object? text)=>text is string s&&Version.TryParse(s,out var v)?
        new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision)):null;

    public sealed record UpdateOffer(bool Ready,string Hint);
    // The directory, control panel and submission route all use the same test.
    public static UpdateOffer? Offer(Dictionary<string,object?> row,bool panel)
    {
        if(Latest==null||row["game_kind"] is not "classified"||row["retired_at"]!=null||
           Parse(row["plugin_version"]) is not Version current||current>=Parse(Latest.Version))return null;
        if(panel||row["process_owner"] is "platform")return new(false,"未绑定 MCSManager，中心无法自动替换文件。可下载更新包，在外部面板手动替换并重启。");
        if(row["center_locked"] is true||row["maintenance"] is true)return new(false,"锁定或维护中");
        if(row["restart_pending"] is true||row["restart_paused"] is true)return new(false,"等待恢复正常守护");
        if(row["rollout"] is "queued" or "paused" or "waiting_stop" ||
           row["plugin_target"]!=null&&row["plugin_verified"]==null&&
           (row["plugin_source"] is not "owner"||row["plugin_job"] is not ("cancelled" or "error" or "invalid_signature" or "auto_rolled_back" or "no_backup")))
            return new(false,"已有更新任务");
        if(row["process_owner"] is not "managed"||row["issued"] is not true||row["connected"] is not true||row["recent"] is not true)
            return new(false,"等待守护程序连接");
        if(row["updater_online"] is not true)return new(false,"未检测到更新服务，请检查守护程序的验签配置");
        if(!Equals(row["process_ack_revision"],row["revision"])||!Equals(row["desired_process"],row["process_status"])||
           row["process_status"] is not ("running" or "stopped")||
           row["process_status"] is "running"&&row["plugin_online"] is not true)
            return new(false,"等待游戏状态确认");
        return new(true,"可一键更新");
    }

    public static async Task QueueOwner(NpgsqlConnection c,Guid id,Guid owner,object? version,string? ip)
    {
        await Request(c,id,owner,"owner",ip,version);
        await Dispatch(c,id,owner,"owner");
    }
    public static async Task<Dictionary<string,object?>> Read(NpgsqlConnection c)
    {
        var p=(await Query(c,"SELECT minimum,revision FROM station_plugin_policy WHERE game='classified'")).Single();
        p["latest"]=Latest?.Version;
        p["digest"]=Latest?.Digest;
        return p;
    }
    public static async Task<IResult> Change(HttpContext h,JsonElement body)
    {
        var a=(WorkspacePrincipal)h.Items["workspace"]!;
        if(!a.Platform||a.Role!="platform")throw new Problem(403,"仅中心平台管理员可以管理插件版本");
        if(Input.Id(body,"actor")!=a.Id)throw new Problem(409,"账号已切换");
        var action=Input.Text(body,"action",20);
        if(action is not ("minimum" or "all" or "single"))throw new Problem(400,"无效操作");
        Guid? server=action=="single"?Input.Id(body,"server"):null;
        if(!body.TryGetProperty("revision",out var version)||version.ValueKind!=JsonValueKind.Number||!version.TryGetInt64(out var revision))
            throw new Problem(400,"需要策略版本");
        var c=(NpgsqlConnection)h.Items["connection"]!;
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var p=(await Query(c,"SELECT minimum,revision FROM station_plugin_policy WHERE game='classified' FOR UPDATE")).Single();
        if(!Equals(p["revision"],revision))throw new Problem(409,"版本要求已变化，请刷新");
        var min=p["minimum"] as string;
        if(action=="minimum"){
            if(!body.TryGetProperty("minimum",out var m)||m.ValueKind!=JsonValueKind.String)throw new Problem(400,"缺少最低版本");
            min=m.GetString()!.Trim();
            if(min=="")min=null;
            else if(!Version.TryParse(min,out var number)||number.Build<0||number.Revision>=0||number.ToString()!=min)
                throw new Problem(400,"请输入三段版本号，例如 0.9.7");
        }
        if(action!="minimum"||min!=null){
            if(Latest==null||Input.Text(body,"digest",64)!=Latest.Digest)throw new Problem(409,"签名版本不可用或已变化，请刷新");
            if(Parse(min)>Parse(Latest.Version))throw new Problem(400,"最低要求不能高于已签名版本");
        }
        if(action=="all")await BatchPilot.Check(c,body,false);
        if(action=="minimum")await Query(c,"UPDATE station_plugin_policy SET minimum=@p0,actor=@p1 WHERE game='classified'",min,a.Id);
        await Query(c,"UPDATE station_plugin_policy SET revision=revision+1 WHERE game='classified'");
        var rows=await Query(c,"""
            SELECT s.id,s.center_locked,s.process_owner,s.maintenance,s.restart_pending,
              l.plugin_version,q.target,q.verified,q.source,q.release_id,r.status,r.delivered_at,r.release_id AS current_release
            FROM station_server s LEFT JOIN station_live l ON l.server_id=s.id
            LEFT JOIN station_plugin_requirement q ON q.server_id=s.id
            LEFT JOIN station_rollout r ON r.server_id=s.id
            WHERE s.game_kind='classified' AND s.retired_at IS NULL AND (@p0::uuid IS NULL OR s.id=@p0)
            ORDER BY s.id FOR UPDATE OF s
            """,server);
        if(server!=null&&rows.Count==0)throw new Problem(404,"逻辑服不存在、已移除或不支持此游戏");
        int pending=0,manual=0,skipped=0,current=0;
        var ip=h.Connection.RemoteIpAddress?.ToString();
        foreach(var row in rows){
            var id=(Guid)row["id"]!;
            var live=Parse(row["plugin_version"]);
            // Version requirements are separate from an executable rollout.
            if(action!="minimum" && row["process_owner"] is not "managed"){
                if(server!=null)throw new Problem(409,"此服没有本地守护。请由服主绑定 MCSManager 更新，或手动替换插件。");
                skipped++;
                continue;
            }
            if(action=="minimum"&&(min==null||live>=Parse(min))){
                await Query(c,"""
                    DELETE FROM station_plugin_requirement WHERE server_id=@p0 AND source='minimum' AND verified IS NULL
                      AND NOT EXISTS(SELECT 1 FROM station_rollout r WHERE r.server_id=@p0
                        AND r.release_id=station_plugin_requirement.release_id AND r.status IN ('queued','waiting_stop','installed'))
                    """,id);
                if(min!=null)current++;
                continue;
            }
            if(live==null||row["center_locked"] is true||row["maintenance"] is true||row["restart_pending"] is true||
                row["status"] is "queued" or "paused" or "waiting_stop" ||
                row["verified"]==null&&row["release_id"]!=null&&row["status"] is "installed"){
                skipped++;continue;
            }
            if(live>=Parse(Latest!.Version)){current++;continue;}
            if(row["target"] as string==Latest.Version&&row["verified"]==null&&row["release_id"]==null){
                if(action!="minimum")await Query(c,"UPDATE station_plugin_requirement SET source=@p1,actor=@p2 WHERE server_id=@p0",id,action,a.Id);
            }else await Request(c,id,a.Id,action,ip,row["plugin_version"]);
            if(row["process_owner"] is "managed")pending++;else manual++;
        }
        var result=new{minimum=min,latest=Latest?.Version,pending,manual,skipped,current};
        await Audit(c,server,a.Id.ToString(),a.Role,"plugin."+action,server?.ToString()??"classified","",p,result,ip);
        await tx.CommitAsync();
        return Results.Ok(result);
    }

    public static async Task ResetBinding(NpgsqlConnection c,Guid id,bool retire)
    {
        // Keep revision numbers across credential changes so cached node receipts cannot match a different job.
        await Query(c,"UPDATE station_rollout SET status='cancelled' WHERE server_id=@p0 AND status<>'cancelled'",id);
        await Query(c,"UPDATE station_server SET updater_seen=NULL WHERE id=@p0",id);
        await Query(c,"DELETE FROM station_plugin_requirement WHERE server_id=@p0 AND (@p1 OR verified IS NOT NULL OR source IN ('minimum','owner'))",id,retire);
        await Query(c,"UPDATE station_plugin_requirement SET release_id=NULL WHERE server_id=@p0",id);
    }

    static async Task Request(NpgsqlConnection c,Guid id,Guid actor,string source,string? ip,object? previous)
    {
        await Query(c,"""
            INSERT INTO station_plugin_requirement(server_id,target,actor,source,initial_boot,requested_digest)
            VALUES(@p0,@p1,@p2,@p3,(SELECT boot FROM station_live WHERE server_id=@p0),@p4)
            ON CONFLICT(server_id) DO UPDATE SET target=excluded.target,actor=excluded.actor,source=excluded.source,
              requested=now(),release_id=NULL,verified=NULL,initial_boot=excluded.initial_boot,requested_digest=excluded.requested_digest
            """,id,Latest!.Version,actor,source,Latest.Digest);
        bool owner=source=="owner";
        await Audit(c,id,actor.ToString(),owner?"owner":"platform",owner?"plugin.owner.update":"plugin.required",Latest.Version,"",previous,new{source,Latest.Digest},ip);
    }

    // Called inside the authenticated game-thread heartbeat transaction, after freshness checks.
    public static async Task Observe(NpgsqlConnection c,Guid id,string? version)
    {
        var v=Parse(version);
        if(v==null)return;
        var p=(await Query(c,"""
            SELECT p.minimum,p.actor,q.target,q.verified,r.status,
                   q.initial_boot IS DISTINCT FROM (SELECT boot FROM station_live WHERE server_id=@p0) AS restarted
            FROM station_plugin_policy p
            JOIN station_server s ON s.game_kind=p.game LEFT JOIN station_plugin_requirement q ON q.server_id=s.id
            LEFT JOIN station_rollout r ON r.server_id=s.id AND r.release_id=q.release_id
            WHERE s.id=@p0 AND s.retired_at IS NULL AND (p.minimum IS NOT NULL OR q.target IS NOT NULL)
            """,id)).SingleOrDefault();
        if(p==null)return;
        if(v>=Parse(p["target"])&&p["verified"]==null&&p["restarted"] is true){
            await Query(c,"""
                UPDATE station_rollout r SET status='cancelled' FROM station_plugin_requirement q
                  WHERE q.server_id=@p0 AND r.server_id=q.server_id AND q.release_id=r.release_id
                    AND r.status IN ('queued','waiting_stop')
                """,id);
            await Query(c,"UPDATE station_plugin_requirement SET verified=clock_timestamp() WHERE server_id=@p0",id);
            await Audit(c,id,"node:"+id,"node","plugin.verified",version,"",p["target"],version,null);
        }
        if(v<Parse(p["minimum"])&&Latest!=null&&Parse(Latest.Version)>=Parse(p["minimum"])&&
           (p["target"]==null||p["verified"]!=null&&p["status"] is not ("auto_rolled_back" or "no_backup")||Parse(p["target"])<Parse(p["minimum"])))
            await Request(c,id,(Guid)p["actor"]!,"minimum",null,version);
    }

    // A rollout poll proves that this node has enabled its certificate verifier.
    public static async Task Prepare(NpgsqlConnection c,Guid id,string hash)
    {
        if(Latest==null)return;
        var s=(await Query(c,"""
            UPDATE station_server s SET updater_seen=now() FROM station_node_credential n
            WHERE s.id=@p0 AND s.game_kind='classified' AND n.server_id=s.id AND n.token_hash=@p1
              AND s.process_owner='managed' AND NOT s.center_locked AND NOT s.maintenance AND NOT s.restart_pending
              AND s.retired_at IS NULL RETURNING s.id
            """,id,hash)).SingleOrDefault();
        if(s==null)return;
        var r=(await Query(c,"""
            SELECT q.actor,q.source,q.target,l.plugin_version FROM station_plugin_requirement q
            JOIN station_live l ON l.server_id=q.server_id
            LEFT JOIN station_rollout r ON r.server_id=q.server_id
            WHERE q.server_id=@p0 AND q.verified IS NULL AND q.release_id IS NULL
              AND (r.status IS NULL OR r.status NOT IN ('queued','paused','waiting_stop'))
            """,id)).SingleOrDefault();
        if(r==null||Parse(r["plugin_version"]) is not Version v||v>=Parse(Latest.Version)||Parse(r["target"])>Parse(Latest.Version))return;
        await Dispatch(c,id,(Guid)r["actor"]!,r["source"] is "owner"?"owner":"platform");
    }

    static async Task Dispatch(NpgsqlConnection c,Guid id,Guid actor,string role)
    {
        var release=Guid.NewGuid();
        var manifest=Latest??throw new Problem(409,"签名包未就绪");
        await Query(c,"INSERT INTO station_release(id,server_id,actor,manifest,content) VALUES(@p0,@p1,@p2,@p3::jsonb,@p4)",
            release,id,actor,JsonSerializer.Serialize(manifest),content);
        var revision=await ReleaseRoutes.Queue(c,id,release,"install");
        await Query(c,"""
            UPDATE station_server SET terminate_session=game_session,terminate_before=NULL
            WHERE id=@p0 AND process_owner='managed' AND desired_process='running' AND NOT restart_pending
            """,id);
        await Query(c,"UPDATE station_plugin_requirement SET release_id=@p1,target=@p2,requested_digest=@p3 WHERE server_id=@p0",id,release,manifest.Version,manifest.Digest);
        await Audit(c,id,actor.ToString(),role,"plugin.dispatched",manifest.Version,"",null,new{revision,release,manifest.Digest},null);
    }
}
