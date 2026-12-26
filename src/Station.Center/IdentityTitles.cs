// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using static Store;

static partial class IdentityTitles
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static readonly string[] AllowedRights = ["all", "giveitem", "forceclass", "teleport", "bankick", "other"];
    sealed record Segment(string Text,string? Color);

    public static async Task<object> Read(NpgsqlConnection c,Guid server,string role,string game,Guid? directoryOwner)
    {
        Require(role,game);
        var settings=(await Query(c,"SELECT group_start,title_start,cardinality(native_ids) AS reserved,native_seen FROM station_identity_config WHERE server_id=@p0",server)).SingleOrDefault();
        var groups=await Query(c,"""
            SELECT id,number,name,rights,title,revision,COALESCE(panel_access,cardinality(rights)>0) AS panel_access,reserved_slot
            FROM station_identity_group WHERE server_id=@p0 ORDER BY number
            """,server);
        var members=await Query(c,"""
            SELECT m.uid::text AS uid,m.group_id,m.title_number,m.custom_title,m.revision,m.hide_group_title,g.title AS group_title,
                   g.name AS group_name,g.number AS group_number,p.rights AS effective_rights,
                   p.panel_access,p.reserved_slot,p.bound_account,p.bound_group,p.suspended,
                   CASE WHEN m.hide_group_title THEN '[]'::jsonb WHEN m.custom_title<>'[]' THEN m.custom_title ELSE COALESCE(g.title,'[]') END AS effective_title
            FROM station_identity_member m LEFT JOIN station_identity_group g ON g.server_id=m.server_id AND g.id=m.group_id
            JOIN station_identity_policy p ON p.server_id=m.server_id AND p.uid=m.uid
            WHERE m.server_id=@p0 ORDER BY m.uid LIMIT 500
            """,server);
        var palettes=await Query(c,"SELECT id,name,colors FROM station_identity_palette WHERE server_id=@p0 ORDER BY name",server);
        var accounts=await Query(c,"""
            SELECT account,account_name,team,team_name,priority,permissions FROM station_authorized_account
            WHERE server_id=@p0 ORDER BY priority,account_name,account
            """,server);
        var expected=Digest(JsonSerializer.Serialize(await PolicyRows(c,server),Json));
        var delivery=(await Query(c,"""
            SELECT acknowledged_at,coalesce(identity_issued_hash=@p1 AND policy_digest IS NOT NULL,false) AS issued,
                   coalesce(identity_applied_hash=@p1 AND acknowledged_at>=now()-interval '45 seconds',false) AS confirmed
            FROM station_server WHERE id=@p0
            """,server,expected)).Single();
        var inherited=await TitleSources(c,server,"inherited");
        var nativeTitles=await TitleSources(c,server,"native");
        await AddDirectoryNames(c,server,directoryOwner,members.Concat(inherited).Concat(nativeTitles).ToArray());
        var conflicts=(await Query(c,"SELECT count(DISTINCT uid) AS total FROM station_branch_native WHERE server_id=@p0 AND matches>1",server)).Single()["total"];
        return new{settings,groups,members,inherited,nativeTitles,nativeConflicts=conflicts,palettes,accounts,delivery,allowedRights=AllowedRights};
    }

    public static async Task<object> Write(NpgsqlConnection c,Guid server,Guid actor,string role,string game,JsonElement body,string? ip)
    {
        Require(role,game);
        string action=Input.Text(body,"action",32),reason=Input.AuditNote(body);
        await Query(c,"INSERT INTO station_identity_config(server_id) VALUES(@p0) ON CONFLICT DO NOTHING",server);
        object? before=null;
        object? after=null;
        string? target=null;
        if(action is "title.set" or "title.remove" or "title.restore")
            return await ChangeTitle(c,server,actor,role,body,action,reason,ip);
        if(action=="settings")
        {
            before=(await Query(c,"SELECT group_start,title_start FROM station_identity_config WHERE server_id=@p0",server)).Single();
            after=(await Query(c,"""
                UPDATE station_identity_config SET group_start=@p1,title_start=@p2 WHERE server_id=@p0 RETURNING group_start,title_start
                """,server,Positive(body,"groupStart"),Positive(body,"titleStart"))).Single();
        }
        else if(action is "group.create" or "group.edit" or "group.delete")
        {
            Guid id=action=="group.create"?Guid.NewGuid():Input.Id(body,"groupId");
            target=id.ToString();
            var prior=(await Query(c,"SELECT * FROM station_identity_group WHERE server_id=@p0 AND id=@p1",server,id)).SingleOrDefault();
            before=prior;
            if(action!="group.create")
            {
                if(prior==null)throw new Problem(404,"身份组不存在");
                Revision(body,prior);
            }
            if(action=="group.delete")
            {
                var affected=await Query(c,"UPDATE station_identity_member SET group_id=NULL,revision=revision+1 WHERE server_id=@p0 AND group_id=@p1 RETURNING uid::text",server,id);
                await Query(c,"DELETE FROM station_identity_group WHERE server_id=@p0 AND id=@p1",server,id);
                after=new{revokedMembers=affected};
            }
            else
            {
                string name=Input.Text(body,"name",64);
                var title=Segments(body,"title");
                var rights=Rights(body);
                if(rights.Contains("all")&&(await Query(c,"SELECT 1 FROM station_identity_member WHERE server_id=@p0 AND group_id=@p1 AND bound_account IS NOT NULL LIMIT 1",server,id)).Count>0)
                    throw new Problem(409,"组内存在绑定账号，请使用细分游戏权限");
                var panel=Flag(body,"panelAccess",(bool?)prior?["panel_access"]??rights.Length>0);
                var reserved=Flag(body,"reservedSlot",(bool?)prior?["reserved_slot"]??false);
                int? chosen=OptionalPositive(body,"number");
                int number=prior==null || (chosen!=null&&!Equals(chosen,prior["number"]))
                    ?await Reserve(c,server,id,"group",chosen)
                    :(int)prior["number"]!;
                var data=JsonSerializer.Serialize(title,Json);
                after=(await Query(c,"""
                    INSERT INTO station_identity_group(server_id,id,number,name,rights,title,panel_access,reserved_slot)
                    VALUES(@p0,@p1,@p2,@p3,@p4,@p5::jsonb,@p6,@p7)
                    ON CONFLICT(server_id,id) DO UPDATE SET number=excluded.number,name=excluded.name,rights=excluded.rights,
                      title=excluded.title,panel_access=excluded.panel_access,reserved_slot=excluded.reserved_slot,
                      revision=station_identity_group.revision+1 RETURNING *
                    """,server,id,number,name,rights,data,panel,reserved)).Single();
            }
        }
        else if(action=="member.save")
        {
            string player=Input.Text(body,"uid",20);
            if(!long.TryParse(player,NumberStyles.None,CultureInfo.InvariantCulture,out long uid)||uid<=0)throw new Problem(400,"请输入有效的数字玩家 UID");
            target=uid.ToString(CultureInfo.InvariantCulture)+"@classified";
            Guid? group=body.TryGetProperty("groupId",out var g)&&g.ValueKind!=JsonValueKind.Null?Input.Id(body,"groupId"):null;
            if(group!=null&&(await Query(c,"SELECT 1 FROM station_identity_group WHERE server_id=@p0 AND id=@p1",server,group)).Count==0)
                throw new Problem(404,"身份组不存在或属于其他服");
            var title=Segments(body,"title");
            var prior=(await Query(c,"SELECT * FROM station_identity_member WHERE server_id=@p0 AND uid=@p1",server,uid)).SingleOrDefault();
            before=prior;
            if(prior!=null)Revision(body,prior);
            Guid? linked=(Guid?)prior?["bound_account"], team=(Guid?)prior?["bound_group"];
            var suspended=prior?["binding_revoked"] is true;
            if(body.TryGetProperty("accountId",out var field)){
                if(field.ValueKind==JsonValueKind.Null){
                    if(linked.HasValue&&group.HasValue)throw new Problem(409,"解绑时须同时移除游戏身份组，个人头衔可保留");
                    linked=null;team=null;suspended=false;
                }else{
                    linked=Input.Id(body,"accountId");
                    team=Input.Id(body,"teamId");
                    if((await Query(c,"""
                        SELECT 1 FROM station_authorized_account WHERE server_id=@p0 AND account=@p1 AND team=@p2
                        """,server,linked,team)).Count==0)throw new Problem(403,"该成员不在本服管理组或权限已变化");
                    if((await Query(c,"""
                        SELECT 1 FROM station_identity_member WHERE server_id=@p0 AND bound_account=@p1 AND uid<>@p2
                        """,server,linked,uid)).Count!=0)throw new Problem(409,"该成员在本服已绑定其他 UID");
                    suspended=false;
                }
            }
            if(linked!=null&&group!=null&&(await Query(c,"SELECT 1 FROM station_identity_group WHERE server_id=@p0 AND id=@p1 AND 'all'=ANY(rights)",server,group)).Count>0)
                throw new Problem(409,"绑定账号请使用细分游戏权限，不能授予 all");
            if(prior==null&&group==null&&title.Length==0&&linked==null)throw new Problem(400,"请分配身份组或个人头衔");
            int? number=(int?)prior?["title_number"];
            int? chosen=OptionalPositive(body,"number");
            if(title.Length!=0&&(number==null||chosen!=null&&chosen!=number))
                number=await Reserve(c,server,Guid.NewGuid(),"title",chosen);
            after=(await Query(c,"""
                INSERT INTO station_identity_member(server_id,uid,group_id,title_number,custom_title,bound_account,bound_group,binding_revoked)
                VALUES(@p0,@p1,@p2,@p3,@p4::jsonb,@p5,@p6,@p7)
                ON CONFLICT(server_id,uid) DO UPDATE SET group_id=excluded.group_id,title_number=excluded.title_number,
                  bound_account=excluded.bound_account,bound_group=excluded.bound_group,binding_revoked=excluded.binding_revoked,
                  custom_title=excluded.custom_title,hide_group_title=station_identity_member.hide_group_title
                    AND excluded.custom_title='[]' AND excluded.group_id=station_identity_member.group_id AND excluded.group_id IS NOT NULL,
                  revision=station_identity_member.revision+1
                RETURNING uid::text,group_id,title_number,custom_title,revision,bound_account,bound_group,binding_revoked
                """,server,uid,group,number,JsonSerializer.Serialize(title,Json),linked,team,suspended)).Single();
        }
        else if(action is "palette.save" or "palette.delete")
        {
            if(!body.TryGetProperty("paletteId",out var paletteField)&&action=="palette.delete")throw new Problem(400,"请选择颜色预设");
            Guid id=paletteField.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null?Guid.NewGuid():Input.Id(body,"paletteId");
            target=id.ToString();
            before=(await Query(c,"SELECT * FROM station_identity_palette WHERE server_id=@p0 AND id=@p1",server,id)).SingleOrDefault();
            if(action=="palette.delete")
            {
                if(before==null)throw new Problem(404,"颜色预设不存在");
                await Query(c,"DELETE FROM station_identity_palette WHERE server_id=@p0 AND id=@p1",server,id);
            }
            else
            {
                string name=Input.Text(body,"name",48);
                if(!body.TryGetProperty("colors",out var values)||values.ValueKind!=JsonValueKind.Array||values.GetArrayLength() is <1 or >24)
                    throw new Problem(400,"请添加 1 到 24 个颜色");
                var colors=values.EnumerateArray().Select(item=>NormalizeColor(item)??throw new Problem(400,"颜色为空")).ToArray();
                if((await Query(c,"SELECT 1 FROM station_identity_palette WHERE server_id=@p0 AND name=@p1 AND id<>@p2",server,name,id)).Count!=0)
                    throw new Problem(409,"本服已有同名预设");
                after=(await Query(c,"""
                    INSERT INTO station_identity_palette VALUES(@p0,@p1,@p2,@p3)
                    ON CONFLICT(server_id,id) DO UPDATE SET name=excluded.name,colors=excluded.colors RETURNING *
                    """,server,id,name,colors)).Single();
            }
        }
        else throw new Problem(400,"未知头衔管理操作");
        await Audit(c,server,actor.ToString(),role,"identity."+action,target,reason,before,after,ip);
        return new{result=after};
    }

    static Task<List<Dictionary<string,object?>>> PolicyRows(NpgsqlConnection c,Guid server)=>
        Query(c,"""
            SELECT uid,rights,panel_access,reserved_slot,title FROM station_game_identity WHERE server_id=@p0 ORDER BY uid
            """,server);
    public static async Task<string> Append(NpgsqlConnection c,Guid server,StringBuilder payload)
    {
        var rows=await PolicyRows(c,server);
        long expires=DateTimeOffset.UtcNow.ToUnixTimeSeconds()/10*10+45;
        var policy=new StringBuilder();
        var fallback=new StringBuilder();
        foreach(var row in rows)
        {
            var rights=(string[]?)row["rights"]??[];
            var segments=JsonSerializer.Deserialize<Segment[]>((string)row["title"]!,Json)!;
            var text=string.Concat(segments.Select(p=>p.Color==null?p.Text:$"<color={p.Color}>{p.Text}</color>"));
            bool panel=(bool)row["panel_access"]!,reserved=(bool)row["reserved_slot"]!;
            var title=Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            var commands=panel?string.Join(',',rights):"";
            fallback.Append(row["uid"]).Append('\t').Append(commands).Append('\t').Append(title).Append('\n');
            policy.Append(row["uid"]).Append('\t').Append(commands).Append('\t').Append(title).Append('\t')
                .Append(panel?'1':'0').Append('\t').Append(reserved?'1':'0').Append('\n');
        }
        payload.Append("Q\tstation-identity-v1\t").Append(expires).Append('\t')
            .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(fallback.ToString()))).Append('\n');
        payload.Append("Q\tstation-identity-v2\t").Append(expires).Append('\t')
            .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(policy.ToString()))).Append('\n');
        return Digest(JsonSerializer.Serialize(rows,Json));
    }

    public static void Map(WebApplication app,NpgsqlDataSource db)
    {
        app.MapPost("/node/{server:guid}/native-group-ids",async(HttpContext h,Guid server,JsonElement body)=>{
            var key=ProcessRoutes.NodeToken(h);
            if(key==null)return Results.Unauthorized();
            if(body.ValueKind!=JsonValueKind.Array||body.GetArrayLength()>10000)return Results.BadRequest();
            var ids=new SortedSet<int>();
            foreach(var value in body.EnumerateArray())if(value.ValueKind!=JsonValueKind.Number||!value.TryGetInt32(out int id)||id<=0)return Results.BadRequest();else ids.Add(id);
            await using var c=await db.OpenConnectionAsync();
            await using var tx=await c.BeginTransactionAsync();
            var allowed=await Query(c,"""
                SELECT 1 FROM station_server s JOIN station_node_credential n ON n.server_id=s.id
                WHERE s.id=@p0 AND n.token_hash=@p1 AND s.game_kind='classified' FOR UPDATE OF s
                """,server,Digest(key));
            if(allowed.Count==0)return Results.Unauthorized();
            await Query(c,"""
                INSERT INTO station_identity_config(server_id,native_ids,native_seen) VALUES(@p0,@p1,now())
                ON CONFLICT(server_id) DO UPDATE SET native_ids=excluded.native_ids,native_seen=excluded.native_seen
                """,server,ids.ToArray());
            await tx.CommitAsync();
            return Results.NoContent();
        });
    }

    static async Task<int> Reserve(NpgsqlConnection c,Guid server,Guid entry,string kind,int? chosen)
    {
        var settings=(await Query(c,"SELECT group_start,title_start,native_ids,native_seen FROM station_identity_config WHERE server_id=@p0",server)).Single();
        if(settings["native_seen"]==null)throw new Problem(409,"等待节点首次读取本服原生组号后再分配 ID");
        var used=(await Query(c,"SELECT number FROM station_identity_number WHERE server_id=@p0",server))
            .Select(row=>(int)row["number"]!).ToHashSet();
        used.UnionWith((int[])settings["native_ids"]!);
        int number=chosen??(int)settings[kind=="group"?"group_start":"title_start"]!;
        if(chosen!=null&&used.Contains(number))throw new Problem(409,"ID 已被本服组、头衔或历史原生映射占用");
        while(used.Contains(number))
        {
            if(number==int.MaxValue)throw new Problem(409,"当前起始值之后没有可用 ID");
            number++;
        }
        await Query(c,"INSERT INTO station_identity_number(server_id,number,kind,entry) VALUES(@p0,@p1,@p2,@p3)",server,number,kind,entry);
        return number;
    }

    static Segment[] Segments(JsonElement body,string key)
    {
        if(!body.TryGetProperty(key,out var item)||item.ValueKind!=JsonValueKind.Array||item.GetArrayLength()>48)
            throw new Problem(400,"头衔最多 48 个色段");
        var result=new List<Segment>();int units=0;
        foreach(var piece in item.EnumerateArray())
        {
            if(piece.ValueKind!=JsonValueKind.Object)throw new Problem(400,"无效的头衔色段");
            string text=piece.TryGetProperty("text",out var t)&&t.ValueKind==JsonValueKind.String?t.GetString()!:"";
            if(text.Length==0||text.Any(ch=>char.IsControl(ch)||ch is '<' or '>'))throw new Problem(400,"头衔只接受普通文字和颜色");
            units+=new StringInfo(text).LengthInTextElements;
            if(units>48||text.Length>192)throw new Problem(400,"头衔最多 48 个可见字符");
            string? color=piece.TryGetProperty("color",out var raw)?NormalizeColor(raw):null;
            result.Add(new(text,color));
        }
        if(result.Sum(x=>x.Text.Length)>192)throw new Problem(400,"头衔内容过长");
        return result.ToArray();
    }

    static string? NormalizeColor(JsonElement color)
    {
        if(color.ValueKind==JsonValueKind.Null)return null;
        var value=color.ValueKind==JsonValueKind.String?color.GetString():null;
        if(value==null||!Regex.IsMatch(value,@"\A#[0-9a-fA-F]{6}\z"))throw new Problem(400,"颜色必须是 #RRGGBB");
        return value.ToUpperInvariant();
    }

    static string[] Rights(JsonElement body)
    {
        if(!body.TryGetProperty("rights",out var values)||values.ValueKind!=JsonValueKind.Array||values.GetArrayLength()>AllowedRights.Length)
            throw new Problem(400,"权限列表无效");
        var rights=values.EnumerateArray().Select(item=>item.ValueKind==JsonValueKind.String?item.GetString()??"": "").ToArray();
        if(rights.Any(value=>!AllowedRights.Contains(value)))throw new Problem(400,"含未知的原生管理权限");
        return rights.Contains("all")?["all"]:rights.Distinct().Order().ToArray();
    }

    static bool Flag(JsonElement body,string key,bool fallback)
    {
        if(!body.TryGetProperty(key,out var value))return fallback;
        if(value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new Problem(400,"无效的原生权限开关");
        return value.GetBoolean();
    }

    static void Revision(JsonElement body,Dictionary<string,object?> current)
    {
        if(!Equals(current["revision"],Positive(body,"revision")))throw new Problem(409,"该记录已更新，请刷新后重试");
    }

    static int Positive(JsonElement body,string field)=>OptionalPositive(body,field)??throw new Problem(400,"缺少 "+field);
    static int? OptionalPositive(JsonElement body,string field)
    {
        if(!body.TryGetProperty(field,out var value)||value.ValueKind==JsonValueKind.Null)return null;
        if(value.ValueKind!=JsonValueKind.Number||!value.TryGetInt32(out int number)||number<1)throw new Problem(400,field+" 必须是正整数");
        return number;
    }

    static void Require(string role,string game)
    {
        if(game!="classified")throw new Problem(409,"此功能目前适配 Classified Site");
        if(role!="owner")throw new Problem(403,"仅服主可配置原生身份组和头衔");
    }
}
