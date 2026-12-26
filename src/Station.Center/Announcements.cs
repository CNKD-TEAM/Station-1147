// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

static class Announcements
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/announcements/site",async(HttpContext context,CancellationToken _)=>{
            var (c,actor)=Session(context);
            await RequireSite(c,actor);
            var notices=await Query(c,"SELECT * FROM station_announcement WHERE server_id IS NULL ORDER BY created DESC LIMIT 100");
            var groups=await Query(c,"SELECT * FROM station_announcement_group ORDER BY name");
            var servers=await Query(c,"SELECT id,name,announcement_group FROM station_server ORDER BY name");
            return Results.Ok(new{notices,groups,servers});
        });
        app.MapPost("/api/announcements/site",async(HttpContext context,JsonElement body)=>{
            var (c,actor)=Session(context);
            await RequireSite(c,actor);
            await using var transaction=await c.BeginTransactionAsync();
            object result=await Change(c,actor,null,body,context.Connection.RemoteIpAddress?.ToString());
            await transaction.CommitAsync();
            return Results.Ok(result);
        });
    }

    static (NpgsqlConnection,Guid) Session(HttpContext context)=>
        ((NpgsqlConnection)context.Items["connection"]!,(Guid)context.Items["account"]!);

    static async Task RequireSite(NpgsqlConnection c,Guid actor)
    {
        if(!await GlobalBans.Reviewer(c,actor))throw new Problem(403,"需要中心全站管理权限");
    }

    public static async Task<object> Change(NpgsqlConnection c,Guid actor,Guid? server,JsonElement body,string? ip)
    {
        string action=Input.Text(body,"action",24);
        string reason=Input.AuditNote(body);
        string role=server==null?"reviewer":"owner";
        bool hasGroup=body.TryGetProperty("groupId",out var g)&&g.ValueKind!=JsonValueKind.Null;
        Guid? group=hasGroup?Input.Id(body,"groupId"):null;
        if(action=="group"){
            if(server!=null)throw new Problem(403,"需要中心全站管理权限");
            var id=Guid.NewGuid();
            await Query(c,"INSERT INTO station_announcement_group VALUES(@p0,@p1)",id,Input.Text(body,"name",80));
            await Log(c,actor,null,role,"announcement.group.create",reason,new{id},ip);
            return new{id};
        }
        if(action=="assign"){
            if(server!=null)throw new Problem(403,"需要中心全站管理权限");
            var id=Input.Id(body,"serverId");
            if(group!=null)await RequireGroup(c,group.Value);
            var changed=await Query(c,"UPDATE station_server SET announcement_group=@p0 WHERE id=@p1 RETURNING id",group,id);
            if(changed.Count==0)throw new Problem(404,"逻辑服不存在");
            await Log(c,actor,id,role,"announcement.group.assign",reason,new{id,group},ip);
            return new{id,group};
        }
        if(action=="revoke"){
            Guid target=Input.Id(body,"announcementId");
            var rows=await Query(c,"""
                UPDATE station_announcement SET revoked=COALESCE(revoked,now())
                WHERE id=@p0 AND server_id IS NOT DISTINCT FROM @p1::uuid RETURNING id
                """,target,server);
            if(rows.Count==0)throw new Problem(404,"公告不存在或超出权限范围");
            await Log(c,actor,server,role,"announcement.revoke",reason,new{id=target},ip);
            return new{id=target};
        }
        if(action!="publish")throw new Problem(400,"未知公告操作");
        if(server!=null&&group!=null)throw new Problem(403,"单服公告不能指定服务器组");
        if(group!=null)await RequireGroup(c,group.Value);
        string title=Input.Text(body,"title",80), text=Input.Text(body,"body",1500);
        var start=When(body,"starts");var end=When(body,"expires");
        bool game=Flag(body,"game"),player=Flag(body,"player");
        if(end<=start||end<=DateTime.UtcNow||(!game&&!player))throw new Problem(400,"请选择有效期限和展示渠道");
        if(game && (title.Length+text.Length>174||title.Concat(text).Any(ch=>char.IsControl(ch)||ch is '<' or '>')))
            throw new Problem(400,"游戏公告限单行纯文本，标题和正文合计 174 字以内");
        var announcement=Guid.NewGuid();
        await Query(c,"""
            INSERT INTO station_announcement(id,actor,server_id,group_id,title,body,starts,expires,game,player)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
            """,announcement,actor,server,group,title,text,start,end,game,player);
        await Log(c,actor,server,role,"announcement.publish",reason,new{announcement,group,title,text,start,end,game,player},ip);
        return new{id=announcement};
    }

    public static async Task QueueGame(NpgsqlConnection c,Guid server)
    {
        await Query(c,"""
            INSERT INTO station_live_command(id,server_id,actor,request_id,boot,kind,message,reason,deadline,announcement_id)
            SELECT gen_random_uuid(),s.id,n.actor,n.id,l.boot,'broadcast','【'||n.title||'】'||n.body,'定时公告',
              LEAST(n.expires,now()+interval '30 seconds'),n.id
            FROM station_server s JOIN station_live l ON l.server_id=s.id
            JOIN station_announcement n ON n.server_id=s.id OR
              (n.server_id IS NULL AND (n.group_id IS NULL OR n.group_id=s.announcement_group))
            WHERE s.id=@p0 AND l.seen>now()-interval '20 seconds'
              AND n.game AND n.revoked IS NULL AND n.starts<=now() AND n.expires>now()
              AND NOT EXISTS (SELECT 1 FROM station_live_command c WHERE c.server_id=s.id AND c.announcement_id=n.id)
            ORDER BY n.starts LIMIT 8 ON CONFLICT DO NOTHING
            """,server);
    }

    public static Task<List<Dictionary<string,object?>>> ForPlayer(NpgsqlConnection c)=>Query(c,"""
        SELECT n.id,n.title,n.body,n.starts,n.expires,s.name AS server,g.name AS server_group
        FROM station_announcement n LEFT JOIN station_server s ON s.id=n.server_id
        LEFT JOIN station_announcement_group g ON g.id=n.group_id
        WHERE n.player AND n.revoked IS NULL AND n.starts<=now() AND n.expires>now()
        ORDER BY n.starts DESC LIMIT 50
        """);

    static async Task RequireGroup(NpgsqlConnection c,Guid group)
    {
        if((await Query(c,"SELECT 1 FROM station_announcement_group WHERE id=@p0",group)).Count==0)
            throw new Problem(404,"服务器组不存在");
    }

    static bool Flag(JsonElement body,string key)=>body.TryGetProperty(key,out var p)&&p.ValueKind==JsonValueKind.True;
    static DateTime When(JsonElement body,string key)
    {
        if(!body.TryGetProperty(key,out var field)||field.ValueKind!=JsonValueKind.String||!field.TryGetDateTimeOffset(out var t))
            throw new Problem(400,"公告时间无效");
        return t.UtcDateTime;
    }

    static Task Log(NpgsqlConnection c,Guid actor,Guid? server,string role,string operation,string reason,object data,string? ip)
        =>Query(c,"""
            INSERT INTO station_audit(server_id,actor,role,operation,reason,after_data,ip)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5::jsonb,@p6::inet)
            """,server,actor.ToString(),role,operation,reason,JsonSerializer.Serialize(data),ip);
}
