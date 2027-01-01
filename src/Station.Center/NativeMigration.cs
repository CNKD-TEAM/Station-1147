// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Store;

static partial class WorkspaceAdmin
{
    static readonly JsonSerializerOptions NativeJson=new(JsonSerializerDefaults.Web){MaxDepth=16};
    sealed record RawGroup(int Number,string Tag,bool Panel,bool ReservedSlot,bool Invalid,string[] Rights,string[] Uids);
    sealed record RawBan(string Uid,string Until,string Reason);
    sealed record RawInventory(RawGroup[] Groups,RawBan[] Bans,string[] Issues,int IssueCount);
    sealed record Piece(string Text,string? Color);
    sealed record NativeGroup(int Number,string Name,bool Panel,bool ReservedSlot,string[] Rights,Piece[] Title,string[] Uids,string Signature);
    sealed record NativeBan(string Uid,DateTime Expires,string Reason,string Key);
    sealed record Inventory(List<NativeGroup> Groups,List<NativeBan> Bans,List<string> Issues);
    sealed record AddedGroup(int Number,Guid Id,string Signature,bool Personal);
    sealed record AddedUser(string Uid,int Number,bool Personal);
    sealed record AddedBan(string Key,Guid Id,string Uid);
    sealed record Changes(List<AddedGroup> Groups,List<AddedUser> Members,List<AddedBan> Bans);
    sealed record Request(string Action,string? Stamp,long Version,string? Mode,Dictionary<string,int>? Choices,int[]? Personal,Guid? Batch,string? Check=null);
    sealed record Plan(List<NativeGroup> Groups,List<NativeBan> Bans,Dictionary<string,int[]> Candidates,
        Dictionary<int,Guid> Prior,List<string> Issues,List<int> Convertible,int Skipped);
    static bool Uid(string? s)=>long.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out var n)&&n>0&&s==n.ToString(CultureInfo.InvariantCulture);
    static string EncodeNative(object value)=>JsonSerializer.Serialize(value,NativeJson);
    static T DecodeNative<T>(string value)=>JsonSerializer.Deserialize<T>(value,NativeJson)??throw new Problem(400,"迁移数据为空");

    static Piece[]? SplitTitle(string tag)
    {
        if(tag.Length>4096||tag.Any(char.IsControl))return null;
        var parts=new List<Piece>();
        var stack=new Stack<string>();
        int i=0,units=0;
        while(i<tag.Length){
            if(tag[i]=='<'){
                var end=tag.IndexOf('>',i);
                if(end<0)return null;
                var marker=tag[i..(end+1)];
                if(Regex.IsMatch(marker,"^<color=#[0-9a-fA-F]{6}>$",RegexOptions.IgnoreCase))stack.Push(marker[7..14].ToUpperInvariant());
                else if(marker.Equals("</color>",StringComparison.OrdinalIgnoreCase)&&stack.Count>0)stack.Pop();
                else return null;
                i=end+1;continue;
            }
            int next=tag.IndexOf('<',i);
            string text=tag[i..(next<0?tag.Length:next)];
            if(text.Contains('>'))return null;
            units+=new StringInfo(text).LengthInTextElements;
            if(units>48)return null;
            parts.Add(new(text,stack.Count>0?stack.Peek():null));
            i+=text.Length;
        }
        return stack.Count!=0||parts.Sum(x=>x.Text.Length)>192?null:parts.ToArray();
    }

    static Inventory Normalize(RawInventory raw)
    {
        if(raw.Groups==null||raw.Bans==null||raw.Issues==null||raw.Groups.Length>1000||raw.Bans.Length>5000||
            raw.Issues.Length>200||raw.Issues.Any(x=>x==null||x.Length>120||x.Contains('\0'))||
            raw.Groups.Any(g=>g?.Uids==null||g.Tag==null||g.Rights==null)||raw.Groups.Sum(g=>g.Uids.Length)>5000)
            throw new Problem(400,"扫描数据不符合要求或超过容量");
        var issues=raw.Issues.ToList();
        if(raw.IssueCount>issues.Count)issues.Add($"另有 {raw.IssueCount-issues.Count} 条原生文件提示");
        var groups=new List<NativeGroup>();
        var blocked=new HashSet<string>();
        foreach(var entries in raw.Groups.GroupBy(x=>x.Number)){
            var group=entries.First();
            var title=SplitTitle(group.Tag);
            // Only recover a truncated final closing tag. Never guess the color or rights.
            if(title==null&&group.Tag.EndsWith("</",StringComparison.Ordinal)&&group.Tag.Length<=4090){
                title=SplitTitle(group.Tag+"color>");
                if(title!=null)issues.Add($"组 {group.Number} 已在预览补全末尾的颜色结束标记，原文件不变");
            }
            if(entries.Count()!=1||group.Invalid||group.Number<=0||title==null||group.Rights.Length>6||
                group.Rights.Any(r=>r is not ("all" or "bankick" or "giveitem" or "forceclass" or "teleport" or "other"))){
                issues.Add($"组 {group.Number} 存在重复组号、未知权限、无效配置或不支持的头衔，已跳过");
                foreach(var entry in entries)blocked.UnionWith(entry.Uids);
                continue;
            }
            string name=string.Concat(title.Select(p=>p.Text)).Trim();
            if(name.Length==0||name.Length>64)name="原生组 "+group.Number;
            string[] rights=group.Rights.Distinct().Order().ToArray();
            if(group.Uids.Any(uid=>!Uid(uid)))issues.Add($"组 {group.Number} 的无效 UID 已跳过");
            var sig=Digest(EncodeNative(new {group.Number,group.Panel,group.ReservedSlot,rights,title}));
            groups.Add(new(group.Number,name,group.Panel,group.ReservedSlot,rights,title,group.Uids.Where(Uid).Distinct().ToArray(),sig));
        }
        groups=groups.Select(g=>g with{Uids=g.Uids.Where(u=>!blocked.Contains(u)).ToArray()}).ToList();
        var bans=new List<NativeBan>();
        var keys=new HashSet<string>();
        int index=0;
        foreach(var item in raw.Bans){
            index++;
            if(item==null||!Uid(item.Uid)||!long.TryParse(item.Until,NumberStyles.None,CultureInfo.InvariantCulture,out var until)
                ||until<125911584000000000L||until>2650467743999999999L||item.Reason==null||item.Reason.Length>1000||item.Reason.Contains('\0')){
                issues.Add($"封禁第 {index} 条 UID、理由或时间异常，未知永久值不自动导入");continue;
            }
            var expires=DateTime.FromFileTimeUtc(until-until%10);
            string key=Digest(EncodeNative(new {item.Uid,expires,item.Reason}));
            if(keys.Add(key))bans.Add(new(item.Uid,expires,item.Reason,key));
        }
        return new(groups,bans,issues);
    }

    public static void MapNativeUpload(WebApplication app,NpgsqlDataSource db)
    {
        app.MapPost("/node/{server:guid}/native-inventory",async(HttpContext h,Guid server,JsonElement body)=>{
            var key=ProcessRoutes.NodeToken(h);
            if(key==null)return Results.Unauthorized();
            if(body.ValueKind!=JsonValueKind.Object||!body.TryGetProperty("stamp",out var field)||field.ValueKind!=JsonValueKind.String||
                field.GetString() is not string stamp||stamp.Length!=64||!stamp.All(Uri.IsHexDigit))return Results.BadRequest();
            try{
                await using var c=await db.OpenConnectionAsync();
                await using var tx=await c.BeginTransactionAsync();
                var row=(await Query(c,"""
                    SELECT s.credential_revision,n.version,n.stamp,n.mode,n.authorized_by,
                      (SELECT plugin_version FROM station_live WHERE server_id=s.id) AS plugin_version,
                      n.credential_revision=s.credential_revision AS valid
                    FROM station_server s JOIN station_node_credential k ON k.server_id=s.id
                    LEFT JOIN station_native_scan n ON n.server_id=s.id
                    WHERE s.id=@p0 AND k.token_hash=@p1 AND s.game_kind='classified' FOR UPDATE OF s
                    """,server,Digest(key))).SingleOrDefault();
                if(row==null)return Results.Unauthorized();
                if(row["valid"] is true&&Equals(row["stamp"],stamp)){
                    await Query(c,"UPDATE station_native_scan SET seen=now() WHERE server_id=@p0",server);
                    await tx.CommitAsync();return Results.Text("ok");
                }
                if(!body.TryGetProperty("data",out var raw))return Results.Text("send");
                if(raw.ValueKind!=JsonValueKind.String||raw.GetString() is not string text||Digest(text)!=stamp)return Results.BadRequest();
                var inventory=Normalize(DecodeNative<RawInventory>(text));
                await Query(c,"""
                    INSERT INTO station_native_scan(server_id,credential_revision,stamp,inventory) VALUES(@p0,@p1,@p2,@p3::jsonb)
                    ON CONFLICT(server_id) DO UPDATE SET stamp=@p2,inventory=@p3::jsonb,seen=now(),version=station_native_scan.version+1,
                      mode=CASE WHEN station_native_scan.credential_revision=@p1 THEN station_native_scan.mode ELSE 'once' END,
                      credential_revision=@p1
                    """,server,row["credential_revision"],stamp,EncodeNative(inventory));
                if(row["valid"] is true&&Equals(row["mode"],"watch")&&row["authorized_by"] is Guid actor&&
                    (await Query(c,"""
                        SELECT 1 FROM station_workspace_server ws JOIN station_workspace w ON w.id=ws.workspace_id
                        JOIN station_workspace_login l ON l.id=w.owner_id JOIN station_account a ON a.id=l.id
                        WHERE ws.server_id=@p0 AND w.owner_id=@p1 AND l.owner_enabled AND a.disabled_at IS NULL
                        """,server,actor)).Count==1){
                    var plan=await Preview(c,server,inventory);
                    // The live plugin owns new bans in this mode. A second local import
                    // would remain active after the owner revoked the branch batch.
                    if(plan.Bans.Count>0 && Version.TryParse(row["plugin_version"] as string,out var version) &&
                        version>=new Version(0,9,18) && await NativeBanSync.Scope(c,server)!="-")
                        plan=plan with { Bans=[] };
                    await Import(c,server,actor,stamp,plan,new("import",stamp,0,"watch",null,null,null),true,h.Connection.RemoteIpAddress?.ToString());
                }
                await tx.CommitAsync();return Results.Text("ok");
            }catch(JsonException){return Results.BadRequest();}
            catch(Problem p){return Results.Json(new{error=p.Message},statusCode:p.Status);}
        });
    }

    static async Task<Plan> Preview(NpgsqlConnection c,Guid server,Inventory inventory)
    {
        var prior=new Dictionary<int,Guid>();
        var occupied=(await Query(c,"""
            SELECT n.number,g.id,g.revision FROM station_identity_number n
            LEFT JOIN station_identity_group g ON g.server_id=n.server_id AND g.id=n.entry AND g.number=n.number
            WHERE n.server_id=@p0
            """,server)).ToDictionary(r=>(int)r["number"]!);
        var users=(await Query(c,"SELECT uid::text FROM station_identity_member WHERE server_id=@p0",server))
            .Select(r=>(string)r["uid"]!).ToHashSet();
        var previous=new Dictionary<int,AddedGroup>();
        var known=new HashSet<string>();
        var mappings=new List<AddedUser>();
        foreach(var row in await Query(c,"SELECT changes::text FROM station_native_batch WHERE server_id=@p0 AND undone IS NULL ORDER BY created,id",server)){
            var batch=DecodeNative<Changes>((string)row["changes"]!);
            mappings.AddRange(batch.Members);
            foreach(var g in batch.Groups)previous[g.Number]=g;
            foreach(var m in batch.Members)users.Add(m.Uid);
            foreach(var b in batch.Bans)known.Add(b.Key);
        }
        var issues=new List<string>(inventory.Issues);
        var previousIds=inventory.Groups.Select(g=>g.Number).ToHashSet();
        foreach(var n in previous.Keys.Except(previousIds))
            issues.Add($"原文件未读取到先前导入的组 {n}，不会自动删除，请核对中心权限");
        var pairs=inventory.Groups.SelectMany(g=>g.Uids.Select(u=>(g.Number,u))).ToHashSet();
        foreach(var m in mappings.Where(m=>!pairs.Contains((m.Number,m.Uid))))
            issues.Add($"UID {m.Uid} 在原文件中已不属于组 {m.Number}，中心未自动撤权，请核对");
        var groups=new List<NativeGroup>();
        var candidates=new Dictionary<string,int[]>();
        var convertible=new List<int>();
        var bans=new List<NativeBan>();
        int skipped=0;
        foreach(var g in inventory.Groups){
            if(previous.TryGetValue(g.Number,out var old)){
                if(old.Signature==g.Signature&&occupied.TryGetValue(g.Number,out var r)&&
                    Equals(r["id"],old.Id)&&Equals(r["revision"],1))prior.Add(g.Number,old.Id);
                else if(!old.Personal||old.Signature!=g.Signature||g.Uids.Any(u=>!users.Contains(u)))
                    issues.Add($"组 {g.Number} 已变化或已停用，保留中心配置，跳过成员");
                skipped++;continue;
            }
            if(occupied.ContainsKey(g.Number)){
                issues.Add($"编号 {g.Number} 已被中心占用，跳过该组和成员");skipped++;continue;
            }
            groups.Add(g);
        }
        var valid=groups.Select(g=>g.Number).Concat(prior.Keys).ToHashSet();
        foreach(var set in inventory.Groups.SelectMany(g=>g.Uids.Select(u=>(uid:u,num:g.Number))).GroupBy(x=>x.uid)){
            if(users.Contains(set.Key)){skipped++;continue;}
            var options=set.Select(x=>x.num).ToArray();
            if(options.Any(n=>!valid.Contains(n))){
                issues.Add($"UID {set.Key} 涉及冲突组，已跳过");skipped++;continue;
            }
            candidates[set.Key]=options;
        }
        foreach(var g in groups)
            if(!g.Panel&&!g.ReservedSlot&&g.Rights.Length==0&&g.Title.Length>0&&g.Uids.Length==1&&
                candidates.TryGetValue(g.Uids[0],out var list)&&list.Length==1)convertible.Add(g.Number);
        var active=new HashSet<string>();
        var now=DateTime.UtcNow;
        foreach(var r in await Query(c,"""
            SELECT split_part(player,'@',1) AS uid,expires,original FROM station_penalty
            WHERE server_id=@p0 AND kind='ban' AND proposal_id IS NULL AND ban_group_id IS NULL AND revoked IS NULL
            """,server)){
            var uid=(string)r["uid"]!;
            if(r["expires"] is DateTime expires)
                known.Add(Digest(EncodeNative(new{uid,expires,reason=r["original"]})));
            if(r["expires"]==null||(DateTime)r["expires"]!>now)active.Add(uid);
        }
        var repeats=inventory.Bans.Where(b=>b.Expires>now).GroupBy(b=>b.Uid).Where(a=>a.Count()>1).Select(a=>a.Key).ToHashSet();
        foreach(var b in inventory.Bans){
            if(known.Contains(b.Key)){skipped++;continue;}
            if(b.Expires>now&&(active.Contains(b.Uid)||repeats.Contains(b.Uid))){
                issues.Add($"UID {b.Uid} 有多条有效封禁，跳过冲突项");skipped++;continue;
            }
            bans.Add(b);
        }
        return new(groups,bans,candidates,prior,issues,convertible,skipped);
    }

    static async Task<Changes> Import(NpgsqlConnection c,Guid server,Guid actor,string stamp,Plan plan,Request req,bool automatic,string? ip)
    {
        var personal=(req.Personal??[]).ToHashSet();
        if(personal.Except(plan.Convertible).Any())throw new Problem(409,"只有无权限、无预留位的单人头衔组可转换");
        var changes=new Changes([],[],[]);
        var ids=new Dictionary<int,Guid>(plan.Prior);
        var groupData=new List<object>();
        var memberData=new List<object>();
        var banData=new List<object>();
        var titles=new Dictionary<int,Piece[]>();
        foreach(var g in plan.Groups){
            var id=Guid.NewGuid();
            var custom=personal.Contains(g.Number);
            changes.Groups.Add(new(g.Number,id,g.Signature,custom));
            ids[g.Number]=id;
            if(custom)titles[g.Number]=g.Title;
            else groupData.Add(new{id,g.Number,g.Name,g.Rights,g.Title,g.Panel,reserved=g.ReservedSlot});
        }
        foreach(var (uid,options) in plan.Candidates){
            int number=options.Length==1?options[0]:req.Choices?.GetValueOrDefault(uid)??0;
            if(number==0)continue;
            if(!options.Contains(number))throw new Problem(400,"UID 与所选原生身份组不匹配");
            bool custom=personal.Contains(number);
            changes.Members.Add(new(uid,number,custom));
            memberData.Add(new{uid,gid=custom?(Guid?)null:ids[number],num=custom?(int?)number:null,title=custom?titles[number]:Array.Empty<Piece>()});
        }
        foreach(var ban in plan.Bans){
            var id=Guid.NewGuid();
            changes.Bans.Add(new(ban.Key,id,ban.Uid));
            banData.Add(new{id,player=ban.Uid+"@classified",ban.Reason,ban.Expires});
        }
        if(changes.Groups.Count+changes.Members.Count+changes.Bans.Count==0)return changes;
        await Query(c,"""
            INSERT INTO station_identity_number(server_id,number,kind,entry)
            SELECT @p0,number,CASE WHEN personal THEN 'title' ELSE 'group' END,id
            FROM jsonb_to_recordset(@p1::jsonb) AS g(number int,id uuid,personal bool)
            """,server,EncodeNative(changes.Groups));
        await Query(c,"""
            INSERT INTO station_identity_group(server_id,id,number,name,rights,title,panel_access,reserved_slot)
            SELECT @p0,id,number,name,rights,title,panel,reserved
            FROM jsonb_to_recordset(@p1::jsonb) AS g(id uuid,number int,name text,rights text[],title jsonb,panel bool,reserved bool)
            """,server,EncodeNative(groupData));
        await Query(c,"""
            INSERT INTO station_identity_member(server_id,uid,group_id,title_number,custom_title)
            SELECT @p0,uid,gid,num,title
            FROM jsonb_to_recordset(@p1::jsonb) AS m(uid bigint,gid uuid,num int,title jsonb)
            """,server,EncodeNative(memberData));
        var batch=Guid.NewGuid();
        await Query(c,"""
            INSERT INTO station_native_batch(id,server_id,actor,stamp,automatic,changes)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5::jsonb)
            """,batch,server,actor,stamp,automatic,EncodeNative(changes));
        await Query(c,"""
            INSERT INTO station_penalty(id,server_id,actor,request_id,player,kind,original,expires,translation_status,native_batch)
            SELECT id,@p0,@p1,gen_random_uuid(),player,'ban',reason,expires,'off',@p3
            FROM jsonb_to_recordset(@p2::jsonb) AS b(id uuid,player text,reason text,expires timestamptz)
            """,server,actor,EncodeNative(banData),batch);
        await Audit(c,server,actor.ToString(),"owner","native.import",batch.ToString(),"",null,
            new{stamp,automatic,changes,groupData,banData},ip);
        return changes;
    }

    static async Task UndoNative(NpgsqlConnection c,Guid server,Guid actor,Guid? batch,string? ip)
    {
        var row=(await Query(c,"""
            SELECT id,changes::text FROM station_native_batch WHERE server_id=@p0 AND undone IS NULL
            ORDER BY created DESC,id DESC LIMIT 1 FOR UPDATE
            """,server)).SingleOrDefault();
        if(row==null||!Equals(row["id"],batch))throw new Problem(409,"只能撤回最近一次有效批次，请刷新");
        var changes=DecodeNative<Changes>((string)row["changes"]!);
        var uids=changes.Members.Select(m=>long.Parse(m.Uid)).ToArray();
        var ids=changes.Groups.Select(g=>g.Id).ToArray();
        var bans=changes.Bans.Select(b=>b.Id).ToArray();
        var conflict=new Problem(409,"导入后成员、权限或封禁已被修改或引用，不能安全撤回。请到对应页面核对");
        var members=await Query(c,"DELETE FROM station_identity_member WHERE server_id=@p0 AND uid=ANY(@p1) AND revision=1 RETURNING uid",server,uids);
        if(members.Count!=uids.Length)throw conflict;
        if((await Query(c,"SELECT 1 FROM station_identity_member WHERE server_id=@p0 AND group_id=ANY(@p1) LIMIT 1",server,ids)).Count>0)throw conflict;
        var groups=await Query(c,"DELETE FROM station_identity_group WHERE server_id=@p0 AND id=ANY(@p1) AND revision=1 RETURNING id",server,ids);
        if(groups.Count!=changes.Groups.Count(g=>!g.Personal))throw conflict;
        var removed=await Query(c,"DELETE FROM station_identity_number WHERE server_id=@p0 AND entry=ANY(@p1) RETURNING number",server,ids);
        if(removed.Count!=ids.Length)throw conflict;
        var revoked=await Query(c,"""
            UPDATE station_penalty p SET revoked=now() WHERE server_id=@p0 AND id=ANY(@p1)
            AND kind='ban' AND proposal_id IS NULL AND ban_group_id IS NULL AND revoked IS NULL
            AND NOT EXISTS(SELECT 1 FROM station_proposal WHERE source_ban=p.id) RETURNING id
            """,server,bans);
        if(revoked.Count!=bans.Length)throw conflict;
        await Query(c,"UPDATE station_native_batch SET undone=now(),undone_by=@p1 WHERE id=@p0",batch,actor);
        await Audit(c,server,actor.ToString(),"owner","native.rollback",batch.ToString(),"",changes,null,ip);
    }

    static async Task<Dictionary<string,object?>> NativeRow(NpgsqlConnection c,HttpContext h,Guid server)
    {
        var space=await Owned(c,Account(h));
        return (await Query(c,"""
            SELECT n.stamp,n.version,n.mode,n.seen,n.inventory::text,n.seen>now()-interval '90 seconds'
                AND n.credential_revision=s.credential_revision AND k.server_id IS NOT NULL AS fresh,
                n.credential_revision=s.credential_revision AS valid
            FROM station_server s JOIN station_workspace_server w ON w.server_id=s.id
            LEFT JOIN station_native_scan n ON n.server_id=s.id
            LEFT JOIN station_node_credential k ON k.server_id=s.id
            WHERE w.workspace_id=@p0 AND s.id=@p1 AND station_operable(s.id) AND s.game_kind='classified' FOR UPDATE OF s
            """,space,server)).SingleOrDefault()??throw new Problem(403,"仅所属服主可管理此 Classified Site 逻辑服");
    }

    static async Task<IResult> NativePreview(HttpContext h,Guid server)
    {
        var c=Connection(h);
        await using var tx=await c.BeginTransactionAsync();
        var row=await NativeRow(c,h,server);
        if(row["stamp"]==null)return Results.Ok(new{ready=false});
        var history=await Query(c,"""
            SELECT id,created,automatic,undone,jsonb_array_length(changes->'groups') AS groups,
              jsonb_array_length(changes->'members') AS members,jsonb_array_length(changes->'bans') AS bans
            FROM station_native_batch WHERE server_id=@p0 ORDER BY undone IS NULL DESC,created DESC,id DESC LIMIT 20
            """,server);
        var plan=await Preview(c,server,DecodeNative<Inventory>((string)row["inventory"]!));
        row.Remove("inventory");
        await tx.CommitAsync();
        return Results.Ok(new{ready=true,scan=row,plan,history,check=Digest(EncodeNative(plan))});
    }

    static async Task<IResult> NativeApply(HttpContext h,Guid server,Request req)
    {
        var c=Connection(h);
        var actor=Account(h).Id;
        var ip=h.Connection.RemoteIpAddress?.ToString();
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var row=await NativeRow(c,h,server);
        if(row["stamp"] is not string stamp||req.Stamp!=stamp||!Equals(row["version"],req.Version))
            throw new Problem(409,"扫描版本已变化，请刷新预览");
        Changes results=new([],[],[]);
        var mode=req.Action=="rollback"?"once":req.Mode;
        if(mode is not ("once" or "watch" or "center"))throw new Problem(400,"请选择迁移方式");
        if(req.Action=="rollback")await UndoNative(c,server,actor,req.Batch,ip);
        else if(req.Action=="import"){
            if(row["fresh"] is not true)throw new Problem(409,"请等待当前守护程序重新上报后再导入");
            if(Equals(row["mode"],"center"))throw new Problem(409,"请先解除中心托管再导入");
            var plan=await Preview(c,server,DecodeNative<Inventory>((string)row["inventory"]!));
            if(req.Check!=Digest(EncodeNative(plan)))throw new Problem(409,"中心数据已变化，请刷新确认待导入项");
            results=await Import(c,server,actor,stamp,plan,req,false,ip);
        }else if(req.Action!="mode"||mode=="watch")throw new Problem(400,"请通过确认导入开启增量同步");
        await Query(c,"UPDATE station_native_scan SET mode=@p1,authorized_by=@p2,version=version+1 WHERE server_id=@p0",server,mode,actor);
        await Audit(c,server,actor.ToString(),"owner","native."+ (req.Action=="import"?"confirm":"mode"),server.ToString(),
            "",row["mode"],new{mode,stamp,req.Action},ip);
        await tx.CommitAsync();
        return Results.Ok(new{groups=results.Groups.Count,members=results.Members.Count,bans=results.Bans.Count,mode});
    }
}
