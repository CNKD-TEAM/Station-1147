// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using static Store;

static class PluginMarket
{
    public const string Voice="voice", Version="1.0.0", FileName="Station.Voice.Classified.dll";
    public static void Map(WebApplication app,RouteGroupBuilder workspace)
    {
        PluginDescriptor.Load();
        workspace.MapGet("/market",(Delegate)Index);
        workspace.MapGet("/market/{plugin}/{server:guid}/{platform}",View);
        workspace.MapPost("/market",Change);
        app.MapPost("/node/{id:guid}/market",Agent);
    }
    internal static PluginDescriptor Catalog=>PluginDescriptor.Voice??throw new Problem(503,"插件未通过上架校验，请核对服务端、权限和三端管理页");
    internal static NpgsqlConnection Db(HttpContext h)=>(NpgsqlConnection)h.Items["connection"]!;
    internal static WorkspacePrincipal User(HttpContext h)=>(WorkspacePrincipal)h.Items["workspace"]!;
    internal static async Task<List<Dictionary<string,object?>>> Scope(HttpContext h)
    {
        var a=User(h);
        if(a.Role is not ("member" or "owner"))throw new Problem(403,"请用服主或管理成员身份进入");
        var rows=await Query(Db(h),"""
            SELECT s.id,s.name,station_market_allowed(s.id,'voice') AS allowed,b.id AS branch,b.name AS branch_name,e.version,e.heartbeat,e.result,
            COALESCE(e.heartbeat>now()-interval '7 seconds',false) AS connected,
            COALESCE(e.agent_seen>now()-interval '30 seconds',false) AS reporting,
            COALESCE(e.agent_seen>now()-interval '30 seconds' AND e.writable AND e.agent_build=@p4,false) AS automatic,
            e.present, e.token_hash IS NOT NULL AS installed, e.listeners, e.operation, e.request_id, e.requested_at,
            COALESCE(e.operation IS NOT NULL AND e.requested_at>now()-interval '90 seconds',false) AS pending,
            CASE WHEN l.seen>now()-interval '20 seconds' THEN jsonb_array_length(l.roster) END AS online,
            w.id AS workspace_id,
            CASE WHEN @p0='owner' THEN @p5::text[] ELSE COALESCE((
                SELECT x.permissions FROM station_extension_grant x JOIN station_workspace_member m ON m.group_id=x.group_id
                AND m.workspace_id=w.id WHERE x.server_id=s.id AND x.plugin='voice' AND m.email=@p3
                AND e.token_hash IS NOT NULL LIMIT 1),'{}'::text[]) END AS grants
            FROM station_server s JOIN station_workspace_server ws ON ws.server_id=s.id
            JOIN station_workspace w ON w.id=ws.workspace_id
            LEFT JOIN station_branch_active b ON b.server_id=s.id AND b.workspace_id=w.id
            LEFT JOIN station_extension e ON e.server_id=s.id AND e.plugin='voice'
            LEFT JOIN station_live l ON l.server_id=s.id
            WHERE s.game_kind='classified' AND station_operable(s.id)
            AND NOT EXISTS(SELECT FROM station_plugin_requirement q WHERE q.server_id=s.id AND q.verified IS NULL AND q.source<>'owner')
            AND ((@p0='owner' AND w.owner_id=@p1) OR (@p0='member' AND w.id=@p2 AND EXISTS(
                SELECT FROM station_workspace_member m JOIN station_workspace_group g ON g.id=m.group_id AND g.workspace_id=m.workspace_id
                JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=w.id AND gs.server_id=s.id
                WHERE m.email=@p3 AND m.workspace_id=w.id AND EXISTS(SELECT FROM station_extension_grant x WHERE x.group_id=g.id AND x.server_id=s.id AND x.plugin='voice' AND 'view'=ANY(x.permissions))
                AND station_market_allowed(s.id,'voice') AND e.token_hash IS NOT NULL)))
            ORDER BY connected DESC,online DESC NULLS LAST,s.name,s.id
            """,a.Role,a.Id,a.Scope,a.Email,Version,PluginDescriptor.Voice?.Permissions??Array.Empty<string>());
        return rows;
    }
    internal static async Task<List<object>> MemberPages(HttpContext h){
        var a=User(h);var result=new List<object>();
        if(a.Role!="member")return result;
        var rows=await Query(Db(h),"""
            SELECT p.plugin,p.name,p.version,p.views,s.name AS server,g.permissions
            FROM station_workspace_member m
            JOIN station_effective_group_server gs ON gs.workspace_id=m.workspace_id AND gs.group_id=m.group_id
            JOIN station_extension_grant g ON g.group_id=m.group_id AND g.server_id=gs.server_id
            JOIN station_market_listing p ON p.plugin=g.plugin AND p.views IS NOT NULL
            JOIN station_server s ON s.id=gs.server_id
            WHERE m.workspace_id=@p0 AND m.email=@p1 AND 'view'=ANY(g.permissions)
            AND station_operable(s.id) AND s.game_kind='classified' AND station_market_allowed(s.id,p.plugin)
            AND NOT EXISTS(SELECT FROM station_plugin_requirement q WHERE q.server_id=s.id AND q.verified IS NULL AND q.source<>'owner')
            ORDER BY p.recommended DESC,p.position,p.name,s.name
            """,a.Scope,a.Email);
        foreach(var row in rows){
            var views=JsonSerializer.Deserialize<JsonElement>((string)row["views"]!).GetProperty("pages");
            var allowed=(string[])row["permissions"]!;
            var pages=new Dictionary<string,object>();
            foreach(var platform in new[]{"web","windows","android"}){
                var v=views.GetProperty(platform);
                pages[platform]=new{title=v.GetProperty("title").GetString(),blocks=v.GetProperty("blocks").EnumerateArray()
                    .Where(x=>allowed.Contains(x.GetProperty("permission").GetString())).ToArray()};
            }
            result.Add(new{name=row["name"],version=row["version"],server=row["server"],pages});
        }
        return result;
    }
    static async Task<IResult> Index(HttpContext h)
    {
        var pages=await MemberPages(h);
        var rows=await Scope(h);
        var owner=User(h).Role=="owner";
        var offers=owner?await DeveloperDesk.CatalogRows(Db(h),User(h).Id):null;
        var store=(await Query(Db(h),"SELECT method,note FROM station_market_settings WHERE enabled AND credentials IS NOT NULL")).FirstOrDefault();
        if(PluginDescriptor.Voice==null)offers?.RemoveAll(p=>Equals(p["plugin"],Voice));
        var visible=PluginDescriptor.Voice!=null&&(!owner||(offers??[]).Any(p=>Equals(p["plugin"],Voice)));
        return Results.Ok(new {owner,pages,offers,store,visible,binaryHash=PluginDescriptor.Voice?.Digest,plugins=PluginDescriptor.Voice==null?Array.Empty<JsonElement>():new[]{Catalog.Manifest},hashes=PluginDescriptor.Voice?.Hashes,servers=rows});
    }
    static async Task<IResult> View(HttpContext h,string plugin,Guid server,string platform)
    {
        if(plugin!=Voice||!Catalog.Views.TryGetValue(platform,out var raw))throw new Problem(404,"无此插件页面");
        var s=(await Scope(h)).FirstOrDefault(x=>Equals(x["id"],server)&&x["allowed"] is true&&x["installed"] is true)
            ??throw new Problem(403,"插件尚未连接或当前账号未获授权");
        var groups=User(h).Role=="owner"?await Query(Db(h),"""
            SELECT g.id,g.name,coalesce(x.permissions,'{}'::text[]) AS permissions
            FROM station_workspace_group g JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=g.workspace_id
            LEFT JOIN station_extension_grant x ON x.group_id=g.id AND x.server_id=gs.server_id AND x.plugin='voice'
            WHERE gs.server_id=@p0 AND gs.workspace_id=@p1 ORDER BY g.name
            """,server,s["workspace_id"]):new List<Dictionary<string,object?>>();
        return Results.Ok(new {raw,groups,grants=s["grants"],digest=Catalog.Hashes[platform]});
    }
    static string Origin(IConfiguration settings)
    {
        if(!Uri.TryCreate(settings["Workspace:PublicOrigin"],UriKind.Absolute,out var u)||
           !(u.Scheme=="https"||u.Scheme=="http"&&u.IsLoopback)||u.UserInfo!=""||u.PathAndQuery!="/"||u.Fragment!="")
            throw new Problem(503,"中心尚未设置有效的 HTTPS 地址");
        return u.GetLeftPart(UriPartial.Authority);
    }
    static string Key()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    static byte[] Package(string profile)
    {
        var binary=Catalog.Binary;
        using var ms=new MemoryStream();
        using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true)){
            void Put(string name,byte[] bytes){using var stream=zip.CreateEntry(name).Open();stream.Write(bytes);}
            Put("Plugins/"+FileName,binary);
            Put("Station/voice.txt",Encoding.UTF8.GetBytes(profile));
            Put("README.txt",Encoding.UTF8.GetBytes("仅供当前逻辑服使用。停服后解压到游戏根目录，启服并检查接收人数。由游戏同步接收端。请勿分享整包或 Station/voice.txt。卸载时停服，移除本包中的 DLL 和 voice.txt。"));
        }
        return ms.ToArray();
    }
    static string DigestOf(byte[] data)=>Convert.ToHexString(SHA256.HashData(data));
    static async Task<IResult> Change(HttpContext h,JsonElement body,IConfiguration settings)
    {
        var a=User(h);
        if(a.Role!="owner")throw new Problem(403,"仅服主可变更本服插件");
        var id=Input.Id(body,"server");
        string action=Input.Text(body,"action",16);
        if(Input.Text(body,"plugin",32)!=Voice||action is not ("install" or "uninstall" or "download" or "disable" or "grant"))
            throw new Problem(400,"未知插件或操作");
        var c=Db(h);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var row=(await Scope(h)).FirstOrDefault(x=>Equals(x["id"],id))??throw new Problem(403,"该服务器不在操作范围内");
        if(action is "install" or "download" or "grant"){
            if(row["allowed"] is not true)throw new Problem(403,"请先购买并等待中心开通该服授权");
            if(action!="grant"&&(await Query(c,"SELECT 1 FROM station_market_listing WHERE plugin='voice' AND published")).Count==0)
                throw new Problem(409,"该插件已下架");
            if(action!="grant")await Query(c,"UPDATE station_market_listing SET downloads=downloads+1 WHERE plugin='voice'");
        }
        if(row["pending"] is true &&action!="disable")throw new Problem(409,"已有任务，等待回执或超时后重试");
        if(action=="grant"){
            var group=Input.Id(body,"group");
            if(!body.TryGetProperty("permissions",out var list)||list.ValueKind!=JsonValueKind.Array||list.GetArrayLength()>Catalog.Permissions.Length)
                throw new Problem(400,"请选择插件权限");
            var perms=list.EnumerateArray().Select(e=>e.ValueKind==JsonValueKind.String?e.GetString()!:"").Distinct().ToArray();
            if(perms.Except(Catalog.Permissions).Any()||perms.Length>0&&!perms.Contains("view"))throw new Problem(400,"使用广播前请勾选查看权限");
            if((await Query(c,"""
                INSERT INTO station_extension_grant(server_id,plugin,group_id,permissions)
                SELECT e.server_id,e.plugin,gs.group_id,@p3 FROM station_extension e
                JOIN station_effective_group_server gs ON gs.server_id=e.server_id
                WHERE e.server_id=@p0 AND e.plugin='voice' AND e.token_hash IS NOT NULL AND gs.group_id=@p1 AND gs.workspace_id=@p2
                ON CONFLICT(server_id,plugin,group_id) DO UPDATE SET permissions=excluded.permissions RETURNING group_id
                """,id,group,row["workspace_id"],perms)).Count!=1)throw new Problem(403,"该权限组未授权当前服");
            await Audit(c,id,a.Id.ToString(),a.Role,"market.grant",Voice,"插件权限",null,new{group,perms},h.Connection.RemoteIpAddress?.ToString());
            await tx.CommitAsync();return Results.Ok(new{saved=true});
        }
        bool agent=action is "install" or "uninstall";
        if(agent && row["automatic"] is not true)throw new Problem(409,"节点没有文件写入能力，请下载安装包或手动卸载");
        if(action=="install"&&row["present"] is true&&row["connected"] is true)
            throw new Problem(409,"插件已运行，无需重复安装");
        var job=Guid.NewGuid(); string? key=null;byte[]? package=null;
        if(action=="download"){
            h.Response.Headers.CacheControl="private, no-store";
            key=Key();package=Package(Origin(settings)+"\n"+id+"\n"+key+"\n");
        }
        if(action=="install")Origin(settings);
        await Query(c,"""
            INSERT INTO station_extension(server_id,plugin) VALUES(@p0,'voice') ON CONFLICT DO NOTHING
            """,id);
        if(agent){
            await Query(c,"""
                UPDATE station_extension SET request_id=@p1,requested_at=now(),operation=@p2,result='queued'
                WHERE server_id=@p0 AND plugin='voice'
                """,id,job,action);
        }else if(action=="disable"){
            await Query(c,"""
                UPDATE station_extension SET token_hash=NULL,staged_hash=NULL,heartbeat=NULL,operation=NULL,
                  version=NULL,result='disabled',listeners=0 WHERE server_id=@p0 AND plugin='voice'
                """,id);
        }else{
            await Query(c,"""
                UPDATE station_extension SET staged_hash=@p1,staged_until=now()+interval '24 hours',result='downloaded',
                   operation=NULL WHERE server_id=@p0 AND plugin='voice'
                """,id,Digest(key!));
        }
        if(action=="disable")await Query(c,"DELETE FROM station_extension_grant WHERE server_id=@p0 AND plugin='voice'",id);
        await Audit(c,id,a.Id.ToString(),a.Role,"market."+action,Voice,"语音广播插件",null,new{job,version=Version},h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        if(action is "disable" or "uninstall")VoiceDesk.Drop(id);
        return package!=null?Results.File(package,"application/zip","Station-Voice-"+id+".zip"):Results.Ok(new{job,queued=agent});
    }
    static async Task<IResult> Agent(HttpContext h,Guid id,NpgsqlDataSource db,IConfiguration settings,JsonElement data)
    {
        h.Response.Headers.CacheControl="no-store";
        string? token=ProcessRoutes.NodeToken(h);
        if(token==null)return Results.Unauthorized();
        if(PluginDescriptor.Voice==null)return Results.NoContent();
        if(data.ValueKind!=JsonValueKind.Object||!data.TryGetProperty("build",out var build)||build.ValueKind!=JsonValueKind.String||build.GetString()!=Version)return Results.BadRequest();
        bool same=data.TryGetProperty("hash",out var hash)&&hash.ValueKind==JsonValueKind.String&&hash.GetString()==Catalog.Digest;
        bool Flag(string k)=>data.TryGetProperty(k,out var prop)&&prop.ValueKind==JsonValueKind.True;
        await using var c=await db.OpenConnectionAsync();
        await using var tx=await c.BeginTransactionAsync();
        if((await Query(c,"""
            SELECT 1 FROM station_node_credential t JOIN station_server s ON s.id=t.server_id
            WHERE s.id=@p0 AND t.token_hash=@p1 AND s.game_kind='classified' AND station_operable(s.id)
            AND NOT EXISTS(SELECT FROM station_plugin_requirement q WHERE q.server_id=s.id AND q.verified IS NULL AND q.source<>'owner')
            """,id,Digest(token))).Count==0)return Results.Unauthorized();
        var row=(await Query(c,"""
            INSERT INTO station_extension(server_id,plugin,agent_build,agent_seen,writable,present)
              VALUES(@p0,'voice',@p1,now(),@p2,@p3)
            ON CONFLICT(server_id,plugin) DO UPDATE SET agent_seen=now(),agent_build=@p1,writable=@p2,present=@p3
            RETURNING request_id,operation,result,requested_at>now()-interval '90 seconds' AS valid
            """,id,Version,same&&Flag("writable"),Flag("present"))).Single();
        var reply="idle";
        if(row["operation"] is string op&&row["request_id"] is Guid job){
            if(data.TryGetProperty("receipt",out var rec)&&rec.ValueKind==JsonValueKind.String&&rec.GetString()==job.ToString()){
                var removed=op=="uninstall"&&Flag("ok")&&!Flag("present");
                var installed=op=="install"&&Flag("ok")&&Flag("present");
                await Query(c,"""
                    UPDATE station_extension SET result=@p1,operation=NULL,
                    token_hash=CASE WHEN @p2 THEN NULL ELSE token_hash END,
                    heartbeat=CASE WHEN @p2 THEN NULL ELSE heartbeat END,
                    staged_hash=CASE WHEN @p2 OR NOT @p3 THEN NULL ELSE staged_hash END
                    WHERE server_id=@p0 AND plugin='voice'
                    """,id,removed?"removed":installed?"written":"failed",removed,installed);
                if(removed)await Query(c,"DELETE FROM station_extension_grant WHERE server_id=@p0 AND plugin='voice'",id);
            }else if(row["valid"] is not true){
                await Query(c,"UPDATE station_extension SET result='timeout',operation=NULL WHERE server_id=@p0 AND plugin='voice'",id);
            }else if(op=="install"&&(await Query(c,"SELECT 1 WHERE station_market_allowed(@p0,'voice')",id)).Count==0){
                await Query(c,"UPDATE station_extension SET result='failed',operation=NULL WHERE server_id=@p0 AND plugin='voice'",id);
            }else if(same&&Flag("writable")&&row["result"] is "queued"){
                var secret=op=="install"?Key():"";
                reply=op+"|"+job+"|"+(op=="install"?Origin(settings):"")+"|"+id+"|"+secret;
                await Query(c,"""
                    UPDATE station_extension SET result='sent',staged_hash=@p1,staged_until=now()+interval '24 hours'
                    WHERE server_id=@p0 AND plugin='voice'
                    """,id,secret==""?"":Digest(secret));
            }
        }
        await tx.CommitAsync();return Results.Text(reply);
    }
}
