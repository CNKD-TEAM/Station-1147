// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using static Store;
using static PluginMarket;

static class DeveloperDesk
{
    internal static void Map(WebApplication app,RouteGroupBuilder routes){
        MarketPay.Map(app);
        routes.MapGet("/developer",(Delegate)Dashboard);
        routes.MapPost("/developer",Change);
    }
    static void Require(bool ok,string error,int status=400){if(!ok)throw new Problem(status,error);}
    static int Int(JsonElement b,string field,int min,int max){
        if(!b.TryGetProperty(field,out var p)||p.ValueKind!=JsonValueKind.Number||!p.TryGetInt32(out var n)||n<min||n>max)throw new Problem(400,"请检查数值 "+field);
        return n;
    }
    static bool Flag(JsonElement b,string key)=>b.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.True;
    static byte[] FileData(JsonElement b,string field){
        try{
            var data=Convert.FromBase64String(Input.Text(b,field,2800000));
            Require(data.Length is >0 and <=2097152,"单个文件上限 2 MiB");return data;
        }catch(FormatException){throw new Problem(400,"请重新选择文件");}
    }
    static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static (int cents,string license,int seats) Pricing(JsonElement b){
        int cents=Int(b,"cents",0,99999999);
        var license=cents==0?"server":Input.Text(b,"license",12);
        Require(license is "server" or "branch" or "owner" or "custom","请选择授权范围");
        return (cents,license,license=="custom"?Int(b,"seats",1,100):1);
    }
    static string? Validate(byte[] data,string plugin,string version,bool noPage){
        try{
            using var zip=new ZipArchive(new MemoryStream(data),ZipArchiveMode.Read);
            Require(zip.Entries.Count is >0 and <=300&&zip.Entries.Sum(i=>i.Length)<=12*1024*1024,"源码包最多 300 项，展开后不超过 12 MiB");
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var item in zip.Entries){
                var n=item.FullName;
                Require(names.Add(n)&&!n.StartsWith('/')&&!n.Contains('\\')&&!n.Contains(':')&&!n.Split('/').Any(x=>x is "." or "..")&&
                    ((item.ExternalAttributes>>16)&0xf000)!=0xa000,"请移除重复文件、链接或无效路径");
                Require(item.Name==""||Regex.IsMatch(n,@"\.(cs|csproj|sln|json|txt|xml|md|yml|props|targets|resx|png|jpg)$",RegexOptions.IgnoreCase),"源码包只接受项目源码、文档及图片");
            }
            Require(names.Any(n=>n.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)),"请附上 C# 源文件");
            JsonElement Read(string name){
                var item=zip.GetEntry(name)??throw new Problem(400,"根目录缺少 "+name);
                Require(item.Length is >0 and <=65536,"声明文件最大 64 KiB");
                using var s=item.Open();var bytes=new byte[(int)item.Length];s.ReadExactly(bytes);
                return JsonSerializer.Deserialize<JsonElement>(bytes);
            }
            var m=Read("plugin.json");
            Require(Input.Text(m,"id",40)==plugin&&Input.Text(m,"version",24)==version&&Input.Text(m,"game",30)=="classified","plugin.json 标识、版本或游戏不一致");
            if(noPage){
                Require(m.TryGetProperty("management",out var mg)&&mg.ValueKind==JsonValueKind.False,"无后台插件的 plugin.json 请声明 management 为 false");
                Require(!m.TryGetProperty("permissions",out var perms)||perms.GetArrayLength()==0,"无需管理后台的插件不能声明管理权限");
                Require(!new[]{"android.json","windows.json","web.json"}.Any(names.Contains),"已提供管理页，请取消「无需管理后台」");
                return null;
            }
            Require(!m.TryGetProperty("management",out var mode)||mode.ValueKind==JsonValueKind.True,"插件管理模式与声明不一致");
            var permissions=m.GetProperty("permissions").EnumerateArray().Select(x=>new{id=Input.Text(x,"id",32),name=Input.Text(x,"name",40)}).ToArray();
            var keys=permissions.Select(x=>x.id).ToHashSet();
            Require(keys.Count==permissions.Length&&keys.Contains("view")&&keys.Count<=24&&keys.All(k=>Regex.IsMatch(k,"^[a-z][a-z0-9_.-]{0,31}$")),"请声明唯一的权限及 view 查看权限");
            var pages=new Dictionary<string,object>();
            foreach(var platform in new[]{"web","android","windows"}){
                var v=Read(platform+".json");
                Require(Input.Text(v,"platform",12)==platform&&Input.Text(v,"plugin",40)==plugin&&Input.Text(v,"version",24)==version&&Int(v,"schema",1,1)==1,"请检查 "+platform+" 管理页");
                var blocks=v.GetProperty("blocks").EnumerateArray().Select(x=>new{type=Input.Text(x,"type",24),title=Input.Text(x,"title",60),permission=Input.Text(x,"permission",32),text=Input.Text(x,"text",512)}).ToArray();
                Require(blocks.Length is >0 and <=30&&blocks.All(x=>x.type=="text"&&keys.Contains(x.permission))&&blocks.Any(x=>x.permission=="view"),"通用管理页支持带权限的 text 说明块，至少一项须为 view");
                pages[platform]=new{title=Input.Text(v,"title",80),blocks};
            }
            return JsonSerializer.Serialize(new{permissions,pages});
        }catch(Exception e)when(e is InvalidDataException or IOException or JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or NotSupportedException){
            throw new Problem(400,"无法读取源码 ZIP 或插件声明，检查文件结构和字段类型");
        }
    }
    static void VerifyAssembly(byte[] dll,string plugin,string version){
        try{
            using var pe=new PEReader(new MemoryStream(dll));
            var metadata=pe.GetMetadataReader();
            var assembly=metadata.GetAssemblyDefinition();
            Require(metadata.GetString(assembly.Name)=="Station.Addon."+plugin&&assembly.Version.ToString(3)==version,"请核对程序集名称 Station.Addon."+plugin+" 和版本 "+version);
        }catch(Exception e)when(e is BadImageFormatException or InvalidOperationException or ArgumentException or IOException){
            throw new Problem(400,"请选择已独立构建并审核的托管 DLL");
        }
    }
    internal static async Task<List<Dictionary<string,object?>>> CatalogRows(NpgsqlConnection c,Guid owner){
        return await Query(c,"""
            SELECT p.plugin,p.name,p.description,p.version,p.cents,p.license,p.seats,p.revision,p.recommended,p.position,p.published,
              p.plugin='voice' OR p.views IS NOT NULL AS management,p.digest,p.downloads,
              ARRAY(SELECT ws.server_id FROM station_workspace_server ws JOIN station_workspace w ON w.id=ws.workspace_id
                WHERE w.owner_id=@p0 AND station_operable(ws.server_id) AND station_market_allowed(ws.server_id,p.plugin)) AS allowed
            FROM station_market_listing p WHERE p.published OR EXISTS(SELECT FROM station_market_order o WHERE o.buyer=@p0 AND o.plugin=p.plugin AND o.status='active')
            ORDER BY p.recommended DESC,p.position, p.name,p.plugin
            """,owner);
    }
    static async Task<IResult> Dashboard(HttpContext h){
        var a=User(h);var c=Db(h);
        Require(a.Platform||a.Role=="owner","请使用服主或中心管理员账号",403);
        var devs=await Query(c,"SELECT * FROM station_developer WHERE @p0 OR account_id=@p1 ORDER BY state='pending' DESC,submitted DESC",a.Platform,a.Id);
        var submissions=await Query(c,"""
            SELECT s.id,s.plugin,s.name,s.version,s.description,s.cents,s.license,s.seats,s.views IS NOT NULL AS management,s.status,
             s.created,s.reviewed,s.ai_state,s.ai_report,s.digest,s.note,d.display_name FROM station_market_submission s
             JOIN station_developer d ON d.account_id=s.author WHERE @p0 OR s.author=@p1 ORDER BY s.status='pending' DESC,s.created DESC
            """,a.Platform,a.Id);
        var products=await Query(c,"""
            SELECT p.plugin,p.name,p.version,p.description,p.cents,p.license,p.seats,p.published,p.downloads,p.recommended,p.position,p.revision,
            p.plugin='voice' OR p.views IS NOT NULL AS management,
            (SELECT count(*) FROM station_market_order o WHERE o.plugin=p.plugin AND o.status='active') AS activated
            FROM station_market_listing p WHERE @p0 OR p.author=@p1 ORDER BY p.recommended DESC,p.position,p.name
            """,a.Platform,a.Id);
        var orders=await Query(c,"""
            SELECT o.id,o.name,o.plugin,o.status,o.cents,o.label,o.method,o.created,o.paid,o.decided,o.note,o.trade,o.license,w.name AS workspace
            FROM station_market_order o LEFT JOIN station_workspace w ON w.owner_id=o.buyer
            WHERE @p0 OR o.buyer=@p1 ORDER BY o.status='paid' DESC,o.created DESC
            """,a.Platform,a.Id);
        object? pay=null;
        if(a.Platform)pay=MarketPay.Summary(h,await MarketPay.Load(h,c));
        var review=a.Platform?await MarketReview.Settings(c):null;
        return Results.Ok(new{review,platform=a.Platform,storage=MarketPay.CanStore(h),devs,submissions,products,orders,pay});
    }
    static async Task<IResult> Change(HttpContext h,JsonElement b){
        var a=User(h);var c=Db(h);
        var action=Input.Text(b,"action",24);
        bool admin=a.Platform;
        var publicActions=new[]{"apply","submit","withdraw","source","order","checkout","package","page","permissions"};
        Require(admin||a.Role=="owner"&&publicActions.Contains(action),"仅中心管理员有权操作",403);
        if(action is "runAI" or "testAI"){
            var report=await MarketReview.Run(h,c,action=="testAI"?null:Input.Id(b,"id"),false);
            return Results.Ok(new{report});
        }
        if(action=="check"){
            await MarketPay.Check(h,c,Input.Id(b,"id"));return Results.Ok(new{saved=true});
        }
        string Field(string key,int max=80)=>Input.Text(b,key,max).Trim();
        var note=Input.Text(b,"note",300,false).Trim();
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        IResult reply=Results.Ok(new{saved=true});
        string target=a.Id.ToString();object? audit=null;
        if(action=="ai"){
            await MarketReview.Save(h,c,b);audit=new{provider=Field("provider"),enabled=Flag(b,"enabled")};
        }else if(action=="skip"){
            var kind=Field("kind");var value=Field("value");
            Require(kind=="author"&&Guid.TryParse(value,out _)||kind=="plugin"&&Regex.IsMatch(value,@"\A[a-z][a-z0-9_-]{1,39}\z"),"请检查插件或开发者标识");
            if(Flag(b,"remove"))await Query(c,"DELETE FROM station_market_skip WHERE kind=@p0 AND value=@p1",kind,value);
            else{
                Require(note!="","请填写跳过初审的原因");
                await Query(c,"INSERT INTO station_market_skip VALUES(@p0,@p1,@p2,@p3) ON CONFLICT(kind,value) DO UPDATE SET reason=@p2,actor=@p3",kind,value,note,a.Id);
            }
            target=value;audit=new{kind,note,remove=Flag(b,"remove")};
        }else if(action=="settings"){
            await MarketPay.Save(h,c,b);audit=new{enabled=Flag(b,"enabled"),method=Field("method")};
        }else if(action=="apply"){
            Require(!admin,"请使用服主账号申请");
            Require((await Query(c,"""
                INSERT INTO station_developer(account_id,display_name,summary,state) VALUES(@p0,@p1,@p2,'pending')
                ON CONFLICT(account_id) DO UPDATE SET display_name=@p1,summary=@p2,state='pending',note='',submitted=now(),reviewer=NULL
                WHERE station_developer.state='rejected' RETURNING account_id
                """,a.Id,Field("name",40),Field("summary",400))).Count==1,"已提交或已开通",409);
        }else if(action=="reviewDeveloper"){
            var id=Input.Id(b,"id");target=id.ToString();
            var status=Flag(b,"approve")?"approved":"rejected";
            Require(status=="approved"||note!="","请填写退回原因");
            Require((await Query(c,"UPDATE station_developer SET state=@p1,note=@p2,reviewer=@p3 WHERE account_id=@p0 AND state='pending' RETURNING account_id",
                id,status,note,a.Id)).Count==1,"申请已经处理",409);audit=new{status,note};
        }else if(action=="submit"){
            Require(!admin&&(await Query(c,"SELECT 1 FROM station_developer WHERE account_id=@p0 AND state='approved'",a.Id)).Count==1,"请先申请开发者身份",403);
            var plugin=Field("plugin",40);var version=Field("version",24);
            Require(Regex.IsMatch(plugin,@"\A[a-z][a-z0-9_-]{1,39}\z")&&plugin!="voice","请选择 2 至 40 位小写插件标识，首位为字母");
            Require(Regex.IsMatch(version,@"\A\d{1,5}\.\d{1,5}\.\d{1,5}\z")&&System.Version.TryParse(version,out var v)&&v.ToString(3)==version,"请使用 1.0.0 格式的版本号");
            Require((await Query(c,"SELECT 1 FROM station_market_listing WHERE plugin=@p0 AND (author IS DISTINCT FROM @p1 OR string_to_array(version,'.')::int[] >= string_to_array(@p2,'.')::int[])",plugin,a.Id,version)).Count==0,"标识已被占用或版本未递增",409);
            Require((await Query(c,"SELECT 1 FROM station_market_submission WHERE status='pending' AND plugin=@p0",plugin)).Count==0,"已有同名插件在审核",409);
            var (price,license,seats)=Pricing(b);
            var data=FileData(b,"file");var views=Validate(data,plugin,version,Flag(b,"noPage"));
            if(Flag(b,"validate"))return Results.Ok(new{valid=true,digest=Hash(data)});
            var id=Guid.NewGuid();target=id.ToString();
            var blob=MarketPay.Protector(h,"source."+id).Protect(data);
            await Query(c,"""
                INSERT INTO station_market_submission(id,author,plugin,name,version,description,cents,license,seats,archive,digest,views)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11::jsonb)
                """,id,a.Id,plugin,Field("name",50),version,Field("description",500),price,license,seats,blob,Hash(data),views);
            reply=Results.Ok(new{id});audit=new{plugin,version,price,license,seats};
        }else if(action is "source" or "withdraw" or "review"){
            var id=Input.Id(b,"id");target=id.ToString();
            var s=(await Query(c,"SELECT * FROM station_market_submission WHERE id=@p0 AND (@p1 OR author=@p2) FOR UPDATE",id,admin,a.Id)).SingleOrDefault()??throw new Problem(404,"找不到这份提交");
            if(action=="source"){
                byte[] data;
                try{data=MarketPay.Protector(h,"source."+id).Unprotect((byte[])s["archive"]!);}
                catch(CryptographicException){throw new Problem(503,"无法读取归档，请核对中心密钥");}
                reply=Results.File(data,"application/zip","source-"+id+".zip");
            }else{
                Require(Equals(s["status"],"pending"),"提交已处理",409);
                var status=action=="withdraw"?"withdrawn":Flag(b,"approve")?"approved":"rejected";
                Require(status!="withdrawn"||Equals(s["author"],a.Id),"只能撤回自己的提交",403);
                Require(status!="rejected"||note!="","请填写退回原因");
                if(status=="approved"){
                    var binary=FileData(b,"file");
                    VerifyAssembly(binary,(string)s["plugin"]!,(string)s["version"]!);
                    Require((await Query(c,"""
                        INSERT INTO station_market_listing(plugin,name,version,description,author,cents,license,seats,assembly_data,views,digest)
                        SELECT plugin,name,version,description,author,cents,license,seats,@p1,views,@p2 FROM station_market_submission WHERE id=@p0
                        ON CONFLICT(plugin) DO UPDATE SET name=excluded.name,version=excluded.version,description=excluded.description,
                        cents=excluded.cents,license=excluded.license,seats=excluded.seats,assembly_data=excluded.assembly_data,views=excluded.views,
                        digest=excluded.digest,revision=station_market_listing.revision+1,published=true
                        WHERE station_market_listing.author=excluded.author RETURNING plugin
                        """,id,binary,Hash(binary))).Count==1,"发布冲突",409);
                }
                await Query(c,"UPDATE station_market_submission SET status=@p1,reviewer=@p2,reviewed=now(),note=@p3 WHERE id=@p0",id,status,a.Id,note);
                audit=new{status,note};
            }
        }else if(action=="listing"){
            target=Field("plugin",40);
            var (price,license,seats)=Pricing(b);
            var rank=Int(b,"position",0,9999);var published=Flag(b,"published");var recommended=Flag(b,"recommended")&&published;
            Require((await Query(c,"""
                UPDATE station_market_listing SET cents=@p1,license=@p2,seats=@p3,recommended=@p4,position=@p5,published=@p6,revision=revision+1
                WHERE plugin=@p0 AND revision=@p7 RETURNING plugin
                """,target,price,license,seats,recommended,rank,published,Int(b,"revision",1,int.MaxValue))).Count==1,"商品已被修改，请刷新",409);
            audit=new{price,license,seats,recommended,rank,published};
        }else if(action is "activate" or "revoke"){
            var id=Input.Id(b,"id");target=id.ToString();
            bool approve=action=="activate";
            Require(approve||note!="","请填写撤销理由");
            var changed=await Query(c,"""
                UPDATE station_market_order SET status=@p1,actor=@p2,decided=now(),note=@p3
                WHERE id=@p0 AND status=@p4 AND trade IS NOT NULL AND paid IS NOT NULL AND buyer<>@p2 RETURNING plugin
                """,id,approve?"active":"revoked",a.Id,note,approve?"paid":"active");
            Require(changed.Count==1,"请核对到账状态，不能重复操作或自行开通",409);audit=new{note};
        }else if(action=="checkout"){
            var id=Input.Id(b,"id");target=id.ToString();
            var o=(await Query(c,"SELECT * FROM station_market_order WHERE id=@p0 AND buyer=@p1 AND status='pending'",id,a.Id)).SingleOrDefault()??throw new Problem(409,"没有待支付的订单");
            var options=await MarketPay.Load(h,c);
            Require(Equals(o["merchant"],options.Keys?.Merchant),"请联系中心核对原收款商户",409);
            reply=Results.Ok(MarketPay.Checkout(h,options,id,(int)o["cents"]!,(string)o["method"]!));
        }else if(action is "order" or "package" or "page" or "permissions"){
            var plugin=Field("plugin",40);target=plugin;
            var server=Input.Id(b,"server");
            var servers=await Scope(h);
            var row=servers.FirstOrDefault(r=>Equals(r["id"],server))??throw new Problem(403,"该服不属于当前账号");
            var product=(await Query(c,"SELECT *,station_market_allowed(@p1,plugin) AS allowed FROM station_market_listing WHERE plugin=@p0",plugin,server)).SingleOrDefault()??throw new Problem(404,"找不到插件");
            if(action=="order"){
                Require(product["published"] is true&&product["allowed"] is false&&Equals(product["revision"],Int(b,"revision",1,int.MaxValue)),"已授权或价格、状态已变更，请刷新",409);
                var options=await MarketPay.Load(h,c);var method=Field("method",16);
                var scope=(string)product["license"]!;var cents=(int)product["cents"]!;
                Require(cents>0&&options.Keys!=null&&options.Enabled&&options.Method.Split(',').Contains(method)&&MarketPay.Origin(h)!="","暂未开放该支付方式",409);
                var selected=new HashSet<Guid>{server};Guid? branch=null;
                string label=(string)row["name"]!;
                if(scope=="custom"){
                    Require(b.TryGetProperty("servers",out var array)&&array.ValueKind==JsonValueKind.Array,"请指定游戏服");
                    foreach(var item in array.EnumerateArray()){
                        if(item.ValueKind!=JsonValueKind.String||!item.TryGetGuid(out var sid))throw new Problem(400,"游戏服无效");selected.Add(sid);
                    }
                    Require(selected.Count==(int)product["seats"]!&&servers.Count(r=>selected.Contains((Guid)r["id"]!))==selected.Count,"请按套餐数量选择有权管理的服");
                    label=string.Join("、",servers.Where(r=>selected.Contains((Guid)r["id"]!)).Select(r=>r["name"]));
                }
                if(scope=="branch"){
                    branch=row["branch"] as Guid?;Require(branch.HasValue,"请先加入已启用的分服组");
                    label="分服组 · "+row["branch_name"];
                }
                if(scope=="owner")label="服主名下全部服";
                var targets=selected.Order().ToArray();
                var existing=(await Query(c,"""
                    SELECT id FROM station_market_order WHERE buyer=@p0 AND plugin=@p1 AND status IN ('pending','paid') AND
                    (license='owner' OR @p2='owner' OR targets && @p3 OR (branch IS NOT NULL AND branch=@p4::uuid)) LIMIT 1
                    """,a.Id,plugin,scope,targets,branch)).FirstOrDefault();
                Require(existing==null,"已有待处理订单，请在我的订单中查看",409);
                var id=Guid.NewGuid();target=id.ToString();
                await Query(c,"""
                    INSERT INTO station_market_order(id,buyer,plugin,name,cents,license,targets,branch,label,method,merchant)
                    VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7::uuid,@p8,@p9,@p10)
                    """,id,a.Id,plugin,product["name"],cents,scope,targets,branch,label,method,options.Keys!.Merchant);
                reply=Results.Ok(new{id});audit=new{plugin,cents,scope,targets,branch};
            }else{
                Require(plugin!=Voice&&product["allowed"] is true,"请先获得本服授权",403);
                Require(product["published"] is true||(await Query(c,"SELECT 1 FROM station_market_order WHERE buyer=@p0 AND plugin=@p1 AND status='active'",a.Id,plugin)).Count>0,"插件已下架",409);
                if(action=="package"){
                    var binary=(byte[])product["assembly_data"]!;
                    Require(Hash(binary)==(string)product["digest"]!,"文件摘要不一致",409);
                    using var ms=new MemoryStream();
                    using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true)){
                        using var part=zip.CreateEntry("Plugins/Station.Addon."+plugin+".dll").Open();part.Write(binary);
                    }
                    await Query(c,"UPDATE station_market_listing SET downloads=downloads+1 WHERE plugin=@p0",plugin);
                    reply=Results.File(ms.ToArray(),"application/zip","Station-"+plugin+"-"+server+".zip");audit=new{server};
                }else{
                    Require(product["views"] is string,"本插件没有管理后台",404);
                    reply=await Page(h,b,server,plugin,(string)product["views"]!,row["workspace_id"]!,action=="permissions");
                }
            }
        }else throw new Problem(400,"不支持的开发者中心操作");
        await Audit(c,null,a.Id.ToString(),a.Role,"market."+action,target,"插件市场",null,audit,h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        if(action=="submit")await MarketReview.Run(h,c,Guid.Parse(target),true);
        return reply;
    }
    internal static async Task<IResult> Page(HttpContext h,JsonElement b,Guid server,string plugin,string raw,object workspace,bool save){
        var c=Db(h);var contract=JsonSerializer.Deserialize<JsonElement>(raw);
        var permissions=contract.GetProperty("permissions");
        var keys=permissions.EnumerateArray().Select(x=>x.GetProperty("id").GetString()!).ToArray();
        if(save){
            var group=Input.Id(b,"group");
            Require(b.TryGetProperty("permissions",out var list)&&list.ValueKind==JsonValueKind.Array,"请指定权限");
            var granted=list.EnumerateArray().Select(x=>x.ValueKind==JsonValueKind.String?x.GetString()!:"").Distinct().ToArray();
            Require(granted.All(keys.Contains)&&(granted.Length==0||granted.Contains("view")),"请检查查看权限");
            await Query(c,"INSERT INTO station_extension(server_id,plugin) VALUES(@p0,@p1) ON CONFLICT DO NOTHING",server,plugin);
            Require((await Query(c,"""
                INSERT INTO station_extension_grant(server_id,plugin,group_id,permissions)
                SELECT @p0,@p1,@p2,@p3 FROM station_effective_group_server WHERE server_id=@p0 AND workspace_id=@p4 AND group_id=@p2
                ON CONFLICT(server_id,plugin,group_id) DO UPDATE SET permissions=excluded.permissions RETURNING group_id
                """,server,plugin,group,granted,workspace)).Count==1,"该组无该服权限",403);
            return Results.Ok(new{saved=true});
        }
        string platform=Input.Text(b,"platform",10);
        Require(platform is "web" or "android" or "windows","未知客户端");
        var groups=await Query(c,"""
            SELECT g.id,g.name,coalesce(x.permissions,'{}'::text[]) AS permissions
            FROM station_workspace_group g JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=g.workspace_id
            LEFT JOIN station_extension_grant x ON x.group_id=g.id AND x.server_id=gs.server_id AND x.plugin=@p2
            WHERE gs.server_id=@p0 AND gs.workspace_id=@p1 ORDER BY g.name
            """,server,workspace,plugin);
        return Results.Ok(new{page=contract.GetProperty("pages").GetProperty(platform),permissions,groups});
    }
}
