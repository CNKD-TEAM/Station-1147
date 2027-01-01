// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using System.IO.Compression;
using System.Text.Json;
using static Store;

static class Fleet
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/v2/fleet",List);
        group.MapPost("/v2/fleet/update-package",UpdatePackage);
        group.MapPost("/v2/fleet/plugin-policy",PluginPolicy.Change);
        group.MapPost("/v2/fleet/{server:guid}/plugin-update",UpdatePlugin);
        group.MapPost("/v2/fleet/{server:guid}/plugin-retry",RetryPlugin);
        group.MapPost("/v2/fleet/{server:guid}/node-package",NodePackage);
        group.MapPost("/v2/fleet/{server:guid}/node-update",UpdateNode);
        group.MapPost("/v2/fleet/{server:guid}/desk",InstanceDesk.Handle);
        group.MapPost("/v2/fleet/teams",SaveTeam);
        group.MapPost("/v2/fleet/{server:guid}",Change);
    }
    static NpgsqlConnection Db(HttpContext h)=>(NpgsqlConnection)h.Items["connection"]!;
    static WorkspacePrincipal Actor(HttpContext h)=>(WorkspacePrincipal)h.Items["workspace"]!;
    const string Inventory="""
        SELECT s.id,s.name,s.game_kind,s.node_id,n.name AS host,w.id AS space,w.name AS workspace,
            s.process_owner,s.process_status,s.process_reported_at,s.desired_process,s.process_revision AS revision,
            EXISTS(SELECT FROM station_panel_binding pb WHERE pb.server_id=s.id AND pb.workspace_id=w.id AND pb.revision=s.credential_revision AND s.deploy_mode='mcsm') AS panel_saved,
            s.boot_resume,s.host_boot,s.game_session,s.game_pid,s.node_elevated,s.node_service,
            CASE WHEN s.last_poll IS NOT NULL THEN s.node_version END AS node_version,
            s.node_updater,u.target AS node_target,u.resume_revision IS NOT NULL AS node_resume,
            CASE WHEN u.status IN ('queued','installing') AND u.requested<now()-interval '3 minutes' THEN 'timeout' ELSE u.status END AS node_job,
            s.process_ack_revision,s.process_control_v2,s.restart_paused,s.restart_pending,s.maintenance,s.center_locked,
            NOT station_plugin_ok(s.id) AND (s.ever_connected OR l.server_id IS NOT NULL) AS update_only,
            s.retired_at,s.retired_by,s.successor_id,s.package_port,s.deploy_mode,s.deploy_port,s.deploy_revision,s.removed_by_center,s.credential_revision,s.ever_connected,s.last_poll,
            s.updater_seen,coalesce(s.updater_seen>=now()-interval '20 seconds',false) AS updater_online,
            coalesce(s.game_session=s.terminate_session,false) AS plugin_stop_pinned,q.release_id AS plugin_release,
            q.target AS plugin_target,q.verified AS plugin_verified,q.source AS plugin_source,
            (SELECT status FROM station_rollout WHERE server_id=s.id AND release_id=q.release_id) AS plugin_job,
            CASE WHEN l.game_state->>'round'='unavailable' AND l.seen>=now()-interval '20 seconds'
                THEN (SELECT reason FROM station_audit a WHERE a.server_id=s.id AND a.operation='process.startup.check'
                      AND a.target=l.boot::text ORDER BY a.seq DESC LIMIT 1) END AS startup_hint,
            l.boot AS plugin_boot, pb.xmin::text AS panel_epoch, pb.endpoint LIKE 'http://%' AS panel_http,
            pu.phase AS panel_phase, pu.detail AS panel_detail, pu.finished=false AS panel_busy,
            l.plugin_version,CASE WHEN s.game_kind='classified' THEN l.seen ELSE s.acknowledged_at END AS plugin_seen,
            CASE WHEN s.game_kind='classified' AND l.seen>=now()-interval '20 seconds'
                THEN l.game_state->>'round' END AS round_state,
            coalesce(CASE WHEN s.game_kind='classified' THEN l.seen>=now()-interval '20 seconds'
                ELSE s.acknowledged_at>=now()-make_interval(secs=>@p4) END,false) AS plugin_online,
            s.sync_enabled,s.acknowledged_at,s.refresh_requested,s.refresh_confirmed,s.refresh_attempts,
            EXISTS(SELECT 1 FROM station_node_credential k WHERE k.server_id=s.id) AS issued,
            coalesce(s.process_reported_at>=now()-make_interval(secs=>@p4),false) AS recent,
            coalesce(s.last_poll>=now()-make_interval(secs=>@p4),false) AS connected,
            CASE WHEN l.seen>=now()-interval '20 seconds' THEN jsonb_array_length(l.roster) END AS players,
            CASE WHEN @p0 THEN 'platform' WHEN @p1='owner' THEN 'owner' ELSE g.duty END AS duty,
            (SELECT count(*) FROM station_penalty p WHERE p.server_id=s.id) AS penalties,
            (SELECT count(*) FROM station_proposal p WHERE p.server_id=s.id AND p.status='Pending') AS cases,
            (SELECT count(*) FROM station_player_activity p WHERE p.server_id=s.id) AS histories,
            (SELECT count(*) FROM station_live_command cmd WHERE cmd.server_id=s.id AND cmd.completed IS NULL AND cmd.deadline>now()) AS tasks,
            (SELECT status FROM station_rollout r WHERE r.server_id=s.id) AS rollout,
            appeal.id AS appeal,appeal.description,appeal.applicant,appeal.decision,appeal.comment
        FROM station_server s LEFT JOIN station_workspace_server ws ON ws.server_id=s.id
        LEFT JOIN station_workspace w ON w.id=coalesce(ws.workspace_id,s.retired_space)
        LEFT JOIN station_node_host n ON n.id=s.node_id
        LEFT JOIN station_live l ON l.server_id=s.id
        LEFT JOIN station_panel_binding pb ON pb.server_id=s.id AND pb.workspace_id=w.id AND pb.revision=s.credential_revision AND s.deploy_mode='mcsm'
        LEFT JOIN station_panel_update pu ON pu.server_id=s.id AND pu.space=w.id AND pu.revision=s.credential_revision
        LEFT JOIN station_node_upgrade u ON u.server_id=s.id AND u.credential_revision=s.credential_revision
        LEFT JOIN station_plugin_requirement q ON q.server_id=s.id
        LEFT JOIN station_ops_effective g ON g.server_id=s.id AND g.account_id=@p2
        LEFT JOIN LATERAL (SELECT * FROM station_lock_appeal a WHERE a.server_id=s.id ORDER BY created DESC LIMIT 1) appeal ON true
        WHERE (@p3::uuid IS NULL OR s.id=@p3) AND (@p0 OR NOT s.center_locked)
           AND (@p0 OR @p1='owner' OR station_plugin_ok(s.id)) AND
           (@p0 OR (@p1='owner' AND w.owner_id=@p2) OR (@p1='platform' AND g.duty IS NOT NULL))
        ORDER BY s.retired_at DESC NULLS FIRST,s.name,s.id
        """;

    static async Task<List<Dictionary<string,object?>>> Visible(HttpContext h,Guid? id=null)
    {
        var a=Actor(h);
        var c=Db(h);
        if(a.Role is not ("owner" or "platform"))throw new Problem(403,"当前入口无服务器运维权限");
        var rows=await Query(c,Inventory+(id.HasValue?" FOR UPDATE OF s":""),a.Role=="platform"&&a.Platform,a.Role,a.Id,id,
            (await SiteSettings.Policy(c)).NodeOfflineSeconds);
        if(!a.Platform&&a.Role=="platform"&&rows.Count==0)throw new Problem(403,"中心未分配此运维范围");
        return rows;
    }

    static async Task<IResult> UpdatePlugin(HttpContext h,Guid server,JsonElement body)
    {
        var a=Actor(h);
        if(a.Role!="owner")throw new Problem(403,"仅服主可以更新本服插件");
        if(Input.Id(body,"actor")!=a.Id)throw new Problem(409,"登录账号已切换，请刷新");
        var c=Db(h);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var row=(await Visible(h,server)).SingleOrDefault()??throw new Problem(403,"无权管理该逻辑服");
        var config=h.RequestServices.GetRequiredService<IConfiguration>();
        var panel=InstanceDesk.Bound(config,server)||row["panel_saved"] is true;
        var offer=panel?InstanceDesk.PanelOffer(row):PluginPolicy.Offer(row,false);
        if(offer?.Ready!=true)throw new Problem(409,offer?.Hint??"当前没有可用更新，请刷新");
        if(Input.Text(body,"digest",64)!=PluginPolicy.Latest!.Digest||
           Input.Text(body,"current",32)!=row["plugin_version"] as string||
           !body.TryGetProperty("revision",out var rev)||rev.ValueKind!=JsonValueKind.Number||
           !rev.TryGetInt64(out var expected)||!Equals(row["revision"],expected)||
           !body.TryGetProperty("credential",out var key)||key.ValueKind!=JsonValueKind.Number||
           !key.TryGetInt64(out var generation)||!Equals(row["credential_revision"],generation))
            throw new Problem(409,"插件或节点状态已变化，请刷新后重新确认");
        if(panel)await InstanceDesk.QueuePlugin(h,server,body,row,config,a.Id);
        else {
            if(body.TryGetProperty("panelStamp",out _))throw new Problem(409,"面板绑定已变化，请刷新");
            await PluginPolicy.QueueOwner(c,server,a.Id,row["plugin_version"],h.Connection.RemoteIpAddress?.ToString());
        }
        await tx.CommitAsync();
        return Results.Ok(new{target=PluginPolicy.Latest.Version});
    }

    static async Task<IResult> RetryPlugin(HttpContext h,Guid server,JsonElement body)
    {
        var a=Actor(h);
        if(a.Role!="owner"&&!(a.Role=="platform"&&a.Platform))throw new Problem(403,"仅服主和中心管理员可重试更新");
        if(Input.Id(body,"actor")!=a.Id)throw new Problem(409,"登录账号已切换，请刷新");
        var c=Db(h);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var row=(await Visible(h,server)).SingleOrDefault()??throw new Problem(403,"无权管理该逻辑服");
        var release=Input.Id(body,"release");
        var session=Input.Text(body,"session",32);
        if(row["panel_saved"] is true||InstanceDesk.Bound(h.RequestServices.GetRequiredService<IConfiguration>(),server)||
           row["connected"] is not true||row["node_job"] is "queued" or "installing"||
           !body.TryGetProperty("revision",out var rev)||rev.ValueKind!=JsonValueKind.Number||!rev.TryGetInt64(out var revision)||
           !body.TryGetProperty("credential",out var key)||key.ValueKind!=JsonValueKind.Number||!key.TryGetInt64(out var credential))
            throw new Problem(409,"守护状态已变化，请刷新");
        var result=await Query(c,"""
            UPDATE station_server s SET terminate_session=s.game_session,terminate_before=NULL,
              process_revision=s.process_revision+1,process_reset=false
            WHERE s.id=@p0 AND s.game_kind='classified' AND s.process_owner='managed' AND s.retired_at IS NULL
              AND NOT (s.maintenance OR s.center_locked OR s.restart_pending OR s.restart_paused)
              AND s.process_status='running' AND s.desired_process='running' AND s.process_control_v2
              AND s.game_session=@p1 AND s.game_pid>0 AND s.game_session IS DISTINCT FROM s.terminate_session
              AND s.process_revision=@p2 AND s.process_ack_revision=@p2 AND s.credential_revision=@p3
              AND s.process_reported_at>=clock_timestamp()-interval '10 seconds'
              AND s.updater_seen>=clock_timestamp()-interval '20 seconds'
              AND EXISTS(SELECT FROM station_live l WHERE l.server_id=s.id AND l.seen>=clock_timestamp()-interval '10 seconds'
                         AND l.roster='[]'::jsonb AND l.game_state->>'round'='waiting')
              AND EXISTS(SELECT FROM station_plugin_requirement q JOIN station_rollout r ON r.server_id=q.server_id AND r.release_id=q.release_id
                         WHERE q.server_id=s.id AND q.release_id=@p4 AND q.verified IS NULL AND r.status='waiting_stop'
                         AND r.action='install' FOR UPDATE OF r)
            RETURNING process_revision
            """,server,session,revision,credential,release);
        if(result.Count!=1)throw new Problem(409,"请刷新并确认任务和进程未变、守护在线且已空服等待开局");
        await Audit(c,server,a.Id.ToString(),a.Role,"plugin.retry",release.ToString(),"重新确认空服更新",revision,result[0],h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.NoContent();
    }

    static async Task<IResult> UpdateNode(HttpContext h,Guid server,JsonElement body)
    {
        var a=Actor(h);
        if(a.Role!="owner"&&!(a.Role=="platform"&&a.Platform))throw new Problem(403,"仅服主和中心管理员可更新守护");
        if(Input.Id(body,"actor")!=a.Id)throw new Problem(409,"登录账号已切换，请刷新");
        var c=Db(h);
        await using var tx=await c.BeginTransactionAsync();
        var row=(await Visible(h,server)).SingleOrDefault()??throw new Problem(403,"无权管理该逻辑服");
        var release=NodeUpdates.Latest;
        if(release==null||release.Version!=Input.Text(body,"version",32)||release.Digest!=Input.Text(body,"digest",64))
            throw new Problem(409,"守护发布版本已变化，请刷新");
        if(body.TryGetProperty("batch",out var batch)&&batch.ValueKind==JsonValueKind.True&&
           (!a.Platform||a.Role!="platform"||row["maintenance"] is true||row["restart_paused"] is true||
            !body.TryGetProperty("credential",out var key)||key.ValueKind!=JsonValueKind.Number||!key.TryGetInt64(out var expectedKey)||
            !Equals(row["credential_revision"],expectedKey)||!body.TryGetProperty("revision",out var expected)||
            expected.ValueKind!=JsonValueKind.Number||!expected.TryGetInt64(out var expectedRevision)||!Equals(row["revision"],expectedRevision)))
            throw new Problem(409,"批量更新条件已变化，已跳过该服");
        if(batch.ValueKind==JsonValueKind.True)await BatchPilot.Check(c,body,true);
        bool cycle=body.TryGetProperty("cycle",out var flag)&&flag.ValueKind==JsonValueKind.True;
        if(cycle&&(row["maintenance"] is true||row["restart_paused"] is true||row["process_control_v2"] is not true||
            row["process_status"] is not "running"||row["desired_process"] is not "running"||row["players"] is not 0||
            !Equals(row["process_ack_revision"],row["revision"])||row["game_session"] is not string session||
            Input.Text(body,"session",32)!=session||!body.TryGetProperty("revision",out var v)||v.ValueKind!=JsonValueKind.Number||
            !v.TryGetInt64(out var revision)||!Equals(row["revision"],revision)))
            throw new Problem(409,"请确认本服正在运行、无人在线、名单和进程回报为最新，且未暂停自动重启");
        if(row["update_only"] is true||row["retired_at"]!=null||row["center_locked"] is true||row["restart_pending"] is true||
            row["game_kind"] is not "classified"||row["process_owner"] is not "managed"||
            row["panel_saved"] is true||InstanceDesk.Bound(h.RequestServices.GetRequiredService<IConfiguration>(),server)||
            row["node_updater"] is not true||row["connected"] is not true||row["recent"] is not true||
            !cycle&&(row["process_status"] is not "stopped"||row["desired_process"] is not "stopped")||
            row["node_job"] is "queued" or "installing"||row["rollout"] is "queued" or "waiting_stop"||
            row["plugin_job"] is "installed"&&row["plugin_verified"]==null||
            row["node_version"] is not string prior||prior!=Input.Text(body,"current",32)||
            !Version.TryParse(prior,out var before)||before>=Version.Parse(release.Version))
            throw new Problem(409,"需支持更新的独立守护在线、游戏已停止且无冲突任务，请刷新后重试");
        long? resumeRevision=null;
        if(cycle){
            var stopped=await Query(c,"""
                UPDATE station_server SET desired_process='stopped',process_revision=process_revision+1,process_reset=false,
                    terminate_session=game_session,terminate_before=NULL
                WHERE id=@p0 AND EXISTS(SELECT FROM station_live WHERE server_id=@p0 AND seen>=clock_timestamp()-interval '20 seconds'
                    AND roster='[]'::jsonb AND game_state->>'round'='waiting') RETURNING process_revision
                """,server);
            if(stopped.Count!=1)throw new Problem(409,"只允许在最新名单确认为空且等待开局时更新");
            resumeRevision=(long)stopped[0]["process_revision"]!;
        }
        await Query(c,"""
            INSERT INTO station_node_upgrade(server_id,job,target,digest,prior,actor,credential_revision,status,resume_revision)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,'queued',@p7::bigint)
            ON CONFLICT(server_id) DO UPDATE SET job=excluded.job,target=excluded.target,digest=excluded.digest,
            prior=excluded.prior,actor=excluded.actor,credential_revision=excluded.credential_revision,status='queued',requested=now(),resume_revision=excluded.resume_revision
            """,server,Guid.NewGuid(),release.Version,release.Digest,prior,a.Id,row["credential_revision"],resumeRevision);
        await Audit(c,server,a.Id.ToString(),a.Role,"node.update.request",server.ToString(),"",new{prior},new{release.Version,resumeRevision},h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{target=release.Version});
    }

    static string? NodeRelease(IConfiguration config,out string path)
    {
        var directory=config["Workspace:DeploymentDirectory"];
        path=Path.Combine(directory??"","Station.Node.exe");
        if(string.IsNullOrWhiteSpace(directory)||!File.Exists(path))return null;
        try {return System.Reflection.AssemblyName.GetAssemblyName(path).Version?.ToString(3);}
        catch(Exception ex) when(ex is IOException or BadImageFormatException or UnauthorizedAccessException){return null;}
    }

    static async Task<IResult> UpdatePackage(HttpContext h,JsonElement body)
    {
        var a=Actor(h);
        if(!a.Platform||a.Role!="platform")throw new Problem(403,"仅中心管理员可以下载发布包");
        if(Input.Id(body,"actor")!=a.Id)throw new Problem(409,"登录账号已切换，请刷新");
        var kind=Input.Text(body,"kind",12);
        var release=kind switch {
            "plugin"=>PluginPolicy.Latest,"node"=>NodeUpdates.Latest,
            _=>throw new Problem(400,"发布类型无效")
        };
        if(release==null||Input.Text(body,"version",32)!=release.Version||Input.Text(body,"digest",64)!=release.Digest)
            throw new Problem(409,"签名版本已变化，请刷新后再下载");
        var isNode=kind=="node";
        var filename=isNode?"Station/Station.Node.exe":"Station.Game.Classified.dll";
        var payload=isNode?NodeUpdates.VerifiedBytes(release.Digest):PluginPolicy.VerifiedBytes(release.Digest);
        using var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true)){
            using(var item=zip.CreateEntry(filename).Open())item.Write(payload);
            if(isNode)WorkspaceAdmin.AddServiceTool(zip,"Station/ServiceSetup.ps1");
            WorkspaceAdmin.AddText(zip,"更新说明.txt",(isNode?
                $"守护程序 {release.Version}。先停游戏、退出守护或停止服务，备份并覆盖 Station 下的程序和服务脚本，保留配置与凭据，按原方式启动守护。":
                $"Classified Site 插件 {release.Version}。停服后将旧 DLL 备份到插件目录外，替换同名 DLL，保留原配置，重新开服。")+
                $"\n在服务器控制台核对实际版本。\n{filename} SHA-256  {release.Digest}");
        }
        await Audit(Db(h),null,a.Id.ToString(),a.Role,"release.download",kind,"",null,new{release.Version,release.Digest},h.Connection.RemoteIpAddress?.ToString());
        return Results.File(stream.ToArray(),"application/zip",$"Station-{kind}-{release.Version}.zip");
    }

    static async Task<IResult> NodePackage(HttpContext h,Guid server,JsonElement body)
    {
        var a=Actor(h);
        if(a.Role!="owner"&&!(a.Role=="platform"&&a.Platform))throw new Problem(403,"仅服主和中心管理员可下载守护更新包");
        if(Input.Id(body,"actor")!=a.Id)throw new Problem(409,"登录账号已切换，请刷新");
        var c=Db(h);
        await using var tx=await c.BeginTransactionAsync();
        var row=(await Visible(h,server)).SingleOrDefault()??throw new Problem(403,"无权管理该逻辑服");
        if(row["update_only"] is true||row["retired_at"]!=null||!Equals(row["game_kind"],"classified"))
            throw new Problem(409,"当前逻辑服不适用此更新包");
        var version=NodeRelease(h.RequestServices.GetRequiredService<IConfiguration>(),out var file)
            ??throw new Problem(503,"中心暂无可用的守护更新包");
        if(Input.Text(body,"version",32)!=version)throw new Problem(409,"发布版本已变化，请刷新后再下载");
        using var bytes=new MemoryStream();
        using(var archive=new ZipArchive(bytes,ZipArchiveMode.Create,true)){
            archive.CreateEntryFromFile(file,"Station/Station.Node.exe");
            WorkspaceAdmin.AddServiceTool(archive,"Station/ServiceSetup.ps1");
            WorkspaceAdmin.AddText(archive,"更新说明.txt",$"""
                守护程序 {version} · 仅适用于已安装独立节点的游戏服
                1. 安排维护，先停游戏，再退出对应的守护窗口或停止对应的 Windows 服务。
                2. 备份原目录，将包内 Station 下的两个文件替换到原守护目录。保留 server.json、secrets 和游戏插件。
                3. 按原方式启动守护，确认「运行与守护」显示 {version}，再开服。若启动失败，停止守护并还原备份。
                此包不含绑定凭据，不会自动注册 Windows 服务或更改原设置。仅插件直连无需安装。
                """);
        }
        await Audit(c,server,a.Id.ToString(),a.Role,"node.update.download",server.ToString(),"",null,new{version},h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.File(bytes.ToArray(),"application/zip",$"Station-Node-{version}.zip");
    }

    static async Task<IResult> List(HttpContext h,CancellationToken cancellationToken)
    {
        var a=Actor(h);
        var rows=await Visible(h);
        var config=h.RequestServices.GetRequiredService<IConfiguration>();
        foreach(var row in rows){
            bool panel=InstanceDesk.Bound(config,(Guid)row["id"]!);
            row["mcsm"]=panel||row["panel_saved"] is true;
            if(a.Role=="owner"){
                if(row["mcsm"] is true){
                    row["panel_stamp"]=InstanceDesk.PanelStamp(config,row);
                    row["offer"]=InstanceDesk.PanelOffer(row);
                }else row["offer"]=PluginPolicy.Offer(row,false);
            }
        }
        var grants=a.Platform?await Query(Db(h),"""
            SELECT g.server_id,g.account_id,g.duty,a.name FROM station_ops_grant g
            JOIN station_account a ON a.id=g.account_id ORDER BY a.name
            """):[];
        var spaces=a.Platform?await Query(Db(h),"""
            SELECT w.id,w.name,a.name AS owner FROM station_workspace w JOIN station_account a ON a.id=w.owner_id
            JOIN station_workspace_login l ON l.id=a.id
            WHERE a.disabled_at IS NULL AND l.owner_enabled ORDER BY w.name,w.id
            """):[];
        var teams=a.Platform?await Query(Db(h),TeamQuery+" ORDER BY t.name"):[];
        var pilot=a.Role=="platform"&&a.Platform?await BatchPilot.Current(Db(h)):null;
        return Results.Ok(new{a.Role,a.Platform,a.Name,actor=a.Id,rows,grants,spaces,teams,pilot,nodeLatest=NodeRelease(config,out _),nodeDigest=NodeUpdates.Latest?.Digest,plugin=await PluginPolicy.Read(Db(h))});
    }

    const string TeamQuery="""
        SELECT t.*,
          ARRAY(SELECT server_id FROM station_ops_team_server WHERE team_id=t.id ORDER BY server_id) AS servers,
          ARRAY(SELECT m.account_id FROM station_ops_team_member m WHERE m.team_id=t.id ORDER BY m.account_id) AS members,
          ARRAY(SELECT a.name FROM station_ops_team_member m JOIN station_account a ON m.account_id=a.id
                WHERE m.team_id=t.id ORDER BY m.account_id) AS names
        FROM station_ops_team t
        """;
    static Guid[] Ids(JsonElement body,string field){
        if(!body.TryGetProperty(field,out var list)||list.ValueKind!=JsonValueKind.Array||list.GetArrayLength() is <1 or >200)
            throw new Problem(400,"请勾选 1 到 200 项");
        return list.EnumerateArray().Select(p=>p.ValueKind==JsonValueKind.String&&p.TryGetGuid(out var id)?id:
            throw new Problem(400,"编号无效")).Distinct().ToArray();
    }
    static async Task<IResult> SaveTeam(HttpContext h,JsonElement body){
        var a=Actor(h);var c=Db(h);
        if(!a.Platform)throw new Problem(403,"仅限中心平台管理员管理运维组");
        if(Input.Id(body,"actor")!=a.Id)throw new Problem(409,"登录已变化");
        var id=Input.Id(body,"id");
        var action=Input.Text(body,"action",12);
        if(action is not ("delete" or "save"))throw new Problem(400,"操作无效");
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var prior=(await Query(c,TeamQuery+" WHERE t.id=@p0 FOR UPDATE OF t",id)).SingleOrDefault();
        if(!body.TryGetProperty("version",out var field)||field.ValueKind!=JsonValueKind.Number||
            !field.TryGetInt64(out var version)||!Equals(prior?["version"]??0L,version))throw new Problem(409,"组已变化，请刷新");
        object? next=null;
        if(action=="delete"){
            if(prior==null)throw new Problem(404,"组不存在");
            await Query(c,"DELETE FROM station_ops_team WHERE id=@p0",id);
        }else{
            var servers=Ids(body,"servers");var members=Ids(body,"members");
            var duty=Input.Text(body,"duty",16);var name=Input.Text(body,"name",64).Trim();
            if(duty is not ("observer" or "operator" or "supervisor")||name.Length==0)throw new Problem(400,"组名或权限有误");
            if((await Query(c,"SELECT 1 FROM station_ops_team WHERE id<>@p0 AND lower(name)=lower(@p1)",id,name)).Count>0)
                throw new Problem(409,"运维组重名");
            if((await Query(c,"SELECT id FROM station_server WHERE id=ANY(@p0) AND retired_at IS NULL",servers)).Count!=servers.Length)
                throw new Problem(409,"存在已移除或未知的逻辑服");
            if((await Query(c,"""
                SELECT a.id FROM station_account a JOIN station_workspace_login l ON l.id=a.id
                WHERE a.id=ANY(@p0) AND a.disabled_at IS NULL
                """,members)).Count!=members.Length)throw new Problem(409,"成员已停用或不存在");
            await Query(c,"""
                INSERT INTO station_ops_team(id,name,duty) VALUES(@p0,@p1,@p2)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name,duty=excluded.duty,version=station_ops_team.version+1
                """,id,name,duty);
            await Query(c,"DELETE FROM station_ops_team_member WHERE team_id=@p0",id);
            await Query(c,"DELETE FROM station_ops_team_server WHERE team_id=@p0",id);
            await Query(c,"INSERT INTO station_ops_team_member SELECT @p0,unnest(@p1::uuid[])",id,members);
            await Query(c,"INSERT INTO station_ops_team_server SELECT @p0,unnest(@p1::uuid[])",id,servers);
            next=new{id,name,duty,servers,members,version=version+1};
        }
        await Audit(c,null,a.Id.ToString(),"platform","fleet.team."+action,id.ToString(),"",prior,next,h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{id});
    }

    static async Task<IResult> Change(HttpContext h,Guid server,JsonElement body)
    {
        var a=Actor(h);var c=Db(h);
        var action=Input.Text(body,"action",24);
        var request=Input.Id(body,"requestId");
        if(!body.TryGetProperty("revision",out var revision)||revision.ValueKind!=JsonValueKind.Number||
           !revision.TryGetInt64(out var expected))throw new Problem(400,"需要当前操作版本");
        if(Input.Id(body,"actor")!=a.Id)throw new Problem(409,"登录身份已变化");
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var old=(await Visible(h,server)).SingleOrDefault()??throw new Problem(403,"未获此服的运维权限");
        var prior=(await Query(c,"SELECT * FROM station_fleet_request WHERE actor=@p0 AND request_id=@p1",a.Id,request)).SingleOrDefault();
        if(prior!=null){
            if(!Equals(prior["server_id"],server)||!Equals(prior["action"],action))throw new Problem(409,"操作编号冲突");
            return Results.Ok(new{revision=prior["revision"],repeat=true});
        }
        if(!Equals(expected,old["revision"]))throw new Problem(409,"状态已变更，请刷新后再操作");
        var duty=(string)old["duty"]!;
        bool supervisor=duty is "platform" or "supervisor";
        bool owner=duty=="owner", removed=old["retired_at"]!=null, locked=old["center_locked"] is true;
        bool managed=Equals(old["process_owner"],"managed");
        if(locked&&action is not ("review" or "unlock" or "remove" or "detach" or "appeal"))throw new Problem(403,"请先解除中心锁定");
        bool online=old["recent"] is true;
        var status=old["process_status"] as string;
        if(duty=="observer")throw new Problem(403,"仅授予运维查看权限");
        if(removed&&action is not ("restore" or "grant" or "unlock" or "review"))throw new Problem(409,"该服已移除");
        if(!removed&&old["update_only"] is true&&!(a.Platform&&action is "lock" or "unlock" or "review"))
            throw new Problem(403,"插件未达最低版本，请先更新插件");
        if(locked&&!supervisor&&action!="appeal")throw new Problem(403,"此服已由中心锁定");
        var ip=h.Connection.RemoteIpAddress?.ToString();
        object? detail=null;
        switch(action){
            case "bootOn":case "bootOff":
                if(!owner&&!a.Platform)throw new Problem(403,"仅服主和中心管理员可配置开机策略");
                if(!managed||old["host_boot"]==null||locked)throw new Problem(409,"需要已连接过的新版节点守护模式");
                await Query(c,"UPDATE station_server SET boot_resume=@p1 WHERE id=@p0",server,action=="bootOn");
                break;
            case "terminate":
                if(!owner&&!a.Platform)throw new Problem(403,"仅服主和中心管理员可结束进程");
                if(!managed||!online||InstanceDesk.Bound(h.RequestServices.GetRequiredService<IConfiguration>(),server)||
                   old["game_pid"] is not int gamePid||gamePid<=0||old["game_session"] is not string session||status is not ("running" or "stopping" or "stop_requires_operator")||
                   Input.Text(body,"session",32)!=session)throw new Problem(409,"目标进程已变化，请刷新");
                await Query(c,"""
                    UPDATE station_server SET desired_process='stopped',process_reset=false,restart_pending=false,
                    restart_paused=false,terminate_session=@p1,terminate_before=now()+interval '20 seconds' WHERE id=@p0
                    """,server,session);
                detail=new{pid=old["game_pid"]};break;
            case "sync":
                if(old["issued"] is not true)throw new Problem(409,"请先接入节点");
                if(old["refresh_requested"] is DateTime requested&&requested>DateTime.UtcNow.AddSeconds(-30))
                    throw new Problem(409,"已请求同步，请稍后查看回报");
                await Query(c,"""
                    UPDATE station_server SET refresh_requested=now(),refresh_confirmed=NULL,refresh_attempts=0,
                        policy_digest=NULL WHERE id=@p0
                    """,server);
                break;
            case "grant":
                if(!a.Platform)throw new Problem(403,"需要中心平台管理权");
                var account=Input.Id(body,"account");
                var level=Input.Text(body,"duty",16);
                if(account==a.Id||level is not ("observer" or "operator" or "supervisor" or "remove"))
                    throw new Problem(400,"运维授权对象或职责无效");
                if(level=="remove")await Query(c,"DELETE FROM station_ops_grant WHERE account_id=@p0 AND server_id=@p1",account,server);
                else if((await Query(c,"""
                    INSERT INTO station_ops_grant(account_id,server_id,duty)
                    SELECT a.id,@p1,@p2 FROM station_account a JOIN station_workspace_login l ON l.id=a.id
                    WHERE a.id=@p0 AND a.disabled_at IS NULL
                    ON CONFLICT(account_id,server_id) DO UPDATE SET duty=excluded.duty RETURNING account_id
                    """,account,server,level)).Count==0)throw new Problem(404,"未找到可用管理账号");
                detail=new{account,level};break;
            case "appeal":
                if(!owner||!locked)throw new Problem(403,"仅被锁定的服主可提交复核");
                var description=Input.Text(body,"description",800).Trim();
                if((await Query(c,"""
                    INSERT INTO station_lock_appeal(id,server_id,applicant,description) VALUES(@p0,@p1,@p2,@p3)
                    ON CONFLICT DO NOTHING RETURNING id
                    """,Guid.NewGuid(),server,a.Id,description)).Count==0)throw new Problem(409,"已有待复核的申请");
                break;
            case "review":
                if(!supervisor||Equals(old["applicant"],a.Id))throw new Problem(403,"需要另一名中心主管复核");
                var appeal=Input.Id(body,"appeal");
                var decision=Input.Text(body,"decision",16);
                if(decision is not ("approve" or "reject"))throw new Problem(400,"请选择复核结果");
                if((await Query(c,"""
                    UPDATE station_lock_appeal SET reviewer=@p0,decision=@p1,comment=@p2,reviewed=now()
                    WHERE id=@p3 AND server_id=@p4 AND reviewed IS NULL RETURNING id
                    """,a.Id,decision,Input.Text(body,"comment",800),appeal,server)).Count==0)
                    throw new Problem(409,"申请已处理或不属于该服");
                if(decision=="approve")await Query(c,"UPDATE station_server SET center_locked=false WHERE id=@p0",server);
                detail=new{appeal,decision};break;
            case "lock":case "unlock":
                if(!supervisor)throw new Problem(403,"仅中心主管可设置或解除锁定");
                if(old["appeal"]!=null&&old["decision"]==null)throw new Problem(409,"请先处理该服的锁定复核");
                await Query(c,"""
                    UPDATE station_server SET center_locked=@p1,desired_process='stopped',restart_pending=false,
                        restart_paused=false,process_reset=false WHERE id=@p0
                    """,server,action=="lock");break;
            case "remove":case "detach":case "transfer":
                if(!owner&&!supervisor)throw new Problem(403,"缺少逻辑服删除权限");
                if(action=="transfer"&&!a.Platform)throw new Problem(403,"仅中心管理员可移交");
                if(action=="transfer"&&locked)throw new Problem(409,"请先处理中心锁定");
                if(!body.TryGetProperty("everConnected",out var seen)||seen.ValueKind is not (JsonValueKind.True or JsonValueKind.False)||
                    !Equals(seen.GetBoolean(),old["ever_connected"]))throw new Problem(409,"接入记录发生变化，请刷新确认");
                if(old["rollout"] is "waiting_stop" or "queued" or "paused")throw new Problem(409,"先取消或完成更新任务");
                if(old["ever_connected"] is true){
                    if(action=="detach"){
                        if(managed&&online)throw new Problem(409,"受管进程在线，请先停服");
                        if(!body.TryGetProperty("unknown",out var flag)||flag.ValueKind!=JsonValueKind.True)
                            throw new Problem(400,"请确认本机可能仍在运行");
                    }else if(!managed||!online||status!="stopped"||old["players"] is >0||
                        old["desired_process"] is "running"||old["restart_pending"] is true)
                        throw new Problem(409,"请先停服并等待确认，外部托管或失联请明确选择仅移除接入");
                }
                if(!body.TryGetProperty("credentialRevision",out var cv)||cv.ValueKind!=JsonValueKind.Number||
                    !cv.TryGetInt64(out var cred)||!Equals(cred,old["credential_revision"]))
                    throw new Problem(409,"接入凭据已变更，请刷新");
                await Retire(c,server,(Guid?)old["space"],a);
                if(action=="transfer"){
                    var destination=Input.Id(body,"destination");
                    if(Equals(old["space"],destination))throw new Problem(409,"请选择其他空间");
                    var next=Guid.NewGuid();
                    if((await Query(c,"""
                        SELECT w.id FROM station_workspace w JOIN station_account u ON u.id=w.owner_id
                        JOIN station_workspace_login l ON l.id=u.id
                        WHERE w.id=@p0 AND u.disabled_at IS NULL AND l.owner_enabled FOR UPDATE OF w
                        """,destination)).Count==0)throw new Problem(409,"目标空间不可用");
                    if((await Query(c,"""
                        SELECT 1 FROM station_workspace_server ws JOIN station_server s ON s.id=ws.server_id
                        WHERE ws.workspace_id=@p0 AND lower(s.name)=lower(@p1)
                        """,destination,old["name"])).Count!=0)throw new Problem(409,"目标空间已有同名服");
                    await Query(c,"INSERT INTO station_server(id,name,game_kind,maintenance,desired_process) VALUES(@p0,@p1,@p2,true,'stopped')",next,old["name"],old["game_kind"]);
                    await Query(c,"INSERT INTO station_workspace_server(server_id,workspace_id) VALUES(@p0,@p1)",next,destination);
                    await Query(c,"UPDATE station_server SET successor_id=@p1 WHERE id=@p0",server,next);
                    await Audit(c,next,a.Id.ToString(),duty,"fleet.receive",next.ToString(),"",null,new{destination,maintenance=true},ip);
                    detail=new{successor=next};
                }else detail=new{localState=action=="detach"?"unknown":old["ever_connected"] is true?"stopped":"unbound"};
                break;
            case "restore":
                if(!removed||old["successor_id"]!=null)throw new Problem(409,"仅能恢复已移除且未移交的服");
                if(!supervisor&&(!owner||old["removed_by_center"] is true||!Equals(old["retired_by"],a.Id)||
                    (DateTime)old["retired_at"]!<DateTime.UtcNow.AddDays(-30)))
                    throw new Problem(403,"需要中心主管恢复此服");
                if(old["space"]!=null){
                    if((await Query(c,"""
                        SELECT 1 FROM station_workspace_server ws JOIN station_server s ON s.id=ws.server_id
                        WHERE ws.workspace_id=@p0 AND lower(s.name)=lower(@p1)
                        """,old["space"],old["name"])).Count!=0)throw new Problem(409,"当前有同名逻辑服，请先更改在用服名称");
                    await Query(c,"INSERT INTO station_workspace_server(server_id,workspace_id) VALUES(@p0,@p1)",server,old["space"]);
                }
                await Query(c,"""
                    UPDATE station_server SET retired_at=NULL,retired_by=NULL,retired_space=NULL,removed_by_center=false,
                        desired_process='stopped',maintenance=true,process_owner=NULL,process_status=NULL,process_reported_at=NULL,
                        process_ack_revision=NULL,process_control_v2=false,ever_connected=false WHERE id=@p0
                    """,server);break;
            case "handover":
                if(!owner&&!a.Platform)throw new Problem(403,"仅服主或中心管理员可以安排守护接管");
                if(locked||!managed||!online||status!="untracked_process"||InstanceDesk.Bound(h.RequestServices.GetRequiredService<IConfiguration>(),server)||
                   old["maintenance"] is true||old["restart_pending"] is true||old["game_session"]!=null||
                   old["process_control_v2"] is not true||!Equals(old["process_ack_revision"],expected))
                    throw new Problem(409,"请等待节点回报最新状态，仅可为未接管的独立守护服安排接管");
                // Supervisor.Tick waits for the original game to exit. Never adopt or kill an unknown PID.
                await Query(c,"""
                    UPDATE station_server SET desired_process='running',process_reset=true,restart_paused=false,
                        terminate_session=NULL,terminate_before=NULL WHERE id=@p0
                    """,server);
                detail=new{afterLocalExit=true};break;
            case "start":case "stop":case "restart":case "pause":case "resume":case "maintain":case "end":case "reset":
                if(action is "start" or "restart" or "resume" && old["node_job"] is "queued" or "installing")
                    throw new Problem(409,"守护更新中，请等待版本确认后再启动游戏");
                if(locked)throw new Problem(409,"请先解除中心锁定");
                if(status=="untracked_process"&&action is not ("stop" or "maintain" or "end"))
                    throw new Problem(409,"游戏未由节点启动，请先确认接管方式");
                if(action=="end"&&old["maintenance"] is not true)throw new Problem(409,"当前未维护");
                if(old["restart_pending"] is true&&action is not ("stop" or "maintain"))throw new Problem(409,"请先等待重启完成或停服");
                if(action!="end"&&(!managed||!online))throw new Problem(409,"需要在线的自管守护程序，外部托管请用云面板操作");
                if(old["maintenance"] is true&&action is not ("end" or "stop"))throw new Problem(409,"请先结束维护");
                if(action is "pause" or "resume" or "restart" && old["process_control_v2"] is not true)
                    throw new Problem(409,"需要升级节点守护程序");
                if(action=="start"&&status!="stopped"||action=="restart"&&status!="running"||
                    action=="pause"&&status!="running"||action=="resume"&&old["restart_paused"] is false||
                    action=="reset"&&status!="restart_limit")throw new Problem(409,"当前进程状态不允许此操作");
                if(action=="restart"&&old["players"] is not 0)throw new Problem(409,"安全重启需要有效空服名单");
                var desired=action switch{"start" or "reset" or "pause" or "resume"=>"running",_=>"stopped"};
                await Query(c,"""
                    UPDATE station_server SET desired_process=@p1,process_reset=@p2,restart_paused=@p3,
                        restart_pending=@p4,maintenance=@p5,
                        terminate_session=CASE WHEN @p4 THEN game_session END,terminate_before=NULL WHERE id=@p0
                    """,server,desired,action is "reset" or "start",action=="pause",action=="restart",
                    action=="maintain"||action=="stop"&&old["maintenance"] is true);break;
            default:throw new Problem(400,"未知操作");
        }
        var after=(await Query(c,"""
            UPDATE station_server SET process_revision=process_revision+1
            WHERE id=@p0 RETURNING process_revision AS revision,desired_process,boot_resume,restart_paused,restart_pending,maintenance,center_locked,retired_at
            """,server)).Single();
        await Query(c,"INSERT INTO station_fleet_request VALUES(@p0,@p1,@p2,@p3,@p4)",a.Id,request,server,action,after["revision"]);
        await Audit(c,server,a.Id.ToString(),duty,"fleet."+action,server.ToString(),"",
            new{revision=expected,desired=old["desired_process"],boot=old["boot_resume"],locked,removed},new{after,detail},ip);
        await tx.CommitAsync();
        return Results.Ok(after);
    }

    static async Task Retire(NpgsqlConnection c,Guid server,Guid? space,WorkspacePrincipal a)
    {
        await Query(c,"DELETE FROM station_node_credential WHERE server_id=@p0",server);
        await Query(c,"UPDATE station_identity_member SET binding_revoked=true,revision=revision+1 WHERE server_id=@p0 AND bound_account IS NOT NULL AND NOT binding_revoked",server);
        await Query(c,"DELETE FROM station_workspace_group_server WHERE server_id=@p0",server);
        await Query(c,"DELETE FROM station_workspace_server WHERE server_id=@p0",server);
        if(space.HasValue)await Cooperation.RemoveEmptyGrants(c,space.Value);
        await Query(c,"DELETE FROM station_ban_group_server WHERE server_id=@p0",server);
        await Query(c,"DELETE FROM station_live WHERE server_id=@p0",server);
        await PluginPolicy.ResetBinding(c,server,true);
        await Query(c,"""
            UPDATE station_live_command SET completed=now(),result='failed'
            WHERE server_id=@p0 AND completed IS NULL
            """,server);
        await Query(c,"""
            UPDATE station_server SET retired_at=now(),retired_by=@p1,retired_space=@p2,removed_by_center=@p3,
              last_poll=NULL,acknowledged_at=NULL,acknowledged_boot=NULL,policy_digest=NULL,applied_bans='{}',
              node_id=NULL,refresh_requested=NULL,refresh_confirmed=NULL,refresh_attempts=0,package_root=NULL,package_port=NULL,deploy_mode=NULL,deploy_port=NULL,deploy_revision=deploy_revision+1,credential_revision=credential_revision+1,credential_changed_at=now(),desired_process='stopped',
              process_status=NULL,process_reported_at=NULL,process_reset=false,restart_pending=false,restart_paused=false,
              host_boot=NULL,boot_resume=false,game_session=NULL,game_pid=NULL,terminate_session=NULL,node_service=NULL,node_elevated=NULL,
              maintenance=true,sync_enabled=false,sync_group=NULL WHERE id=@p0
            """,server,a.Id,space,a.Role=="platform");
    }
}
