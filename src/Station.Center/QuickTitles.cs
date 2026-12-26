// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using System.Text.Json;
using Npgsql;
using static Store;

static partial class IdentityTitles
{
    // Resolve only UIDs present on this page and only in the owner's player directory.
    static async Task AddDirectoryNames(NpgsqlConnection c,Guid server,Guid? owner,Dictionary<string,object?>[] rows)
    {
        if(rows.Length==0)return;
        var ids=rows.Select(r=>(string)r["uid"]!+"@classified").Distinct().ToArray();
        var names=(await Query(c,"""
            SELECT DISTINCT ON(n.player) split_part(n.player,'@',1) AS uid,n.nickname
            FROM station_player_name n
            WHERE n.player=ANY(@p0) AND btrim(n.nickname)<>'' AND
              (n.server_id=@p1 OR EXISTS(
                SELECT FROM station_workspace w JOIN station_workspace_history h ON h.workspace_id=w.id
                JOIN station_server s ON s.id=h.server_id
                WHERE w.owner_id=@p2::uuid AND station_operable(s.id) AND s.game_kind='classified' AND h.server_id=n.server_id))
            ORDER BY n.player,n.seen DESC,n.server_id
            """,ids,server,owner)).ToDictionary(n=>(string)n["uid"]!,n=>n["nickname"]);
        foreach(var row in rows)row["nickname"]=names.GetValueOrDefault((string)row["uid"]!);
    }

    static async Task<List<Dictionary<string,object?>>> TitleSources(NpgsqlConnection c,Guid server,string mode,long? uid=null)
    {
        var rows=await Query(c,mode=="native"?"""
            SELECT n.uid::text,n.group_number AS number,n.group_name,n.title AS original_title,
                coalesce(n.local_title,n.title) AS effective_title,n.local_title IS NOT NULL AS changed,
                coalesce(n.local_revision,0) AS revision,'native:'||n.group_number AS source_key
            FROM station_native_title n WHERE n.server_id=@p0 AND (@p1::bigint IS NULL OR n.uid=@p1) ORDER BY n.uid
            """:"""
            SELECT i.uid::text,i.group_name,i.title AS effective_title,i.panel_access,i.rights,s.name AS source,
                i.titles_enabled,i.original_title,i.local_title IS NOT NULL AS changed,
                coalesce(i.local_revision,0) AS revision,'branch:'||i.branch_id||':'||i.leader AS source_key
            FROM station_branch_inherited i JOIN station_server s ON s.id=i.leader
            WHERE station_operable(i.leader) AND i.server_id=@p0 AND (@p1::bigint IS NULL OR i.uid=@p1) ORDER BY i.uid
            """,server,uid);
        foreach(var row in rows)row["check"]=Digest(JsonSerializer.Serialize(row,Json));
        return rows;
    }

    static async Task<object> ChangeTitle(NpgsqlConnection c,Guid server,Guid actor,string role,JsonElement body,
        string action,string reason,string? ip)
    {
        string mode=Input.Text(body,"mode",16);
        var title=action=="title.set"?Segments(body,"title"):[];
        if(action=="title.set"&&!title.Any(x=>!string.IsNullOrWhiteSpace(x.Text)))throw new Problem(400,"请填写头衔或使用删除操作");
        string data=JsonSerializer.Serialize(title,Json);
        var conflict=new Problem(409,"头衔或来源已变化，请刷新列表后重试");
        string target;
        Dictionary<string,object?> before,after;
        if(mode=="group"){
            if(action=="title.restore")throw new Problem(400,"身份组没有上级头衔");
            Guid id=Input.Id(body,"groupId");
            target=id.ToString();
            before=(await Query(c,"SELECT title,revision FROM station_identity_group WHERE server_id=@p0 AND id=@p1 FOR UPDATE",server,id)).SingleOrDefault()??throw conflict;
            Revision(body,before);
            after=(await Query(c,"""
                UPDATE station_identity_group SET title=@p2::jsonb,revision=revision+1
                WHERE server_id=@p0 AND id=@p1 RETURNING title,revision
                """,server,id,data)).Single();
        }else{
            if(!long.TryParse(Input.Text(body,"uid",19),NumberStyles.None,CultureInfo.InvariantCulture,out var uid)||uid<=0)
                throw new Problem(400,"无效的玩家 UID");
            target=uid.ToString(CultureInfo.InvariantCulture)+"@classified";
            if(mode=="personal"){
                before=(await Query(c,"""
                    SELECT custom_title,title_number,group_id,hide_group_title,revision FROM station_identity_member
                    WHERE server_id=@p0 AND uid=@p1 FOR UPDATE
                    """,server,uid)).SingleOrDefault()??throw conflict;
                Revision(body,before);
                if(action=="title.restore"&&before["group_id"]==null)throw conflict;
                int? number=(int?)before["title_number"];
                if(action=="title.set"&&number==null)number=await Reserve(c,server,Guid.NewGuid(),"title",null);
                after=(await Query(c,"""
                    UPDATE station_identity_member SET custom_title=@p2::jsonb,title_number=@p3,
                        hide_group_title=@p4 AND group_id IS NOT NULL,revision=revision+1
                    WHERE server_id=@p0 AND uid=@p1 RETURNING custom_title,title_number,hide_group_title,revision
                    """,server,uid,data,number,action=="title.remove")).Single();
            }else if(mode is "native" or "inherited"){
                // Serialize with native scans. Re-resolve the source, never accept a caller-supplied leader or rights.
                await Query(c,"SELECT id FROM station_server WHERE id=@p0 FOR UPDATE",server);
                before=(await TitleSources(c,server,mode,uid)).SingleOrDefault()??throw conflict;
                if(!Equals(before["check"],Input.Text(body,"check",64))||before.GetValueOrDefault("titles_enabled") is false||
                    (action=="title.restore"&&before["changed"] is not true))throw conflict;
                after=(await Query(c,"""
                    INSERT INTO station_title_override(server_id,uid,source_key,title) VALUES(@p0,@p1,@p2,@p3::jsonb)
                    ON CONFLICT(server_id,uid,source_key) DO UPDATE SET title=excluded.title,
                        revision=station_title_override.revision+1
                    RETURNING title,revision,source_key
                    """,server,uid,before["source_key"],action=="title.restore"?null:data)).Single();
            }else throw new Problem(400,"未知头衔来源");
        }
        await Audit(c,server,actor.ToString(),role,"identity."+action+"."+mode,target,reason,before,after,ip);
        return new{result=after};
    }
}
