// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using System.Text.Json;
using Npgsql;
using static Store;

static class EventIngest
{
    internal sealed record GameEvent(long Index,long At,string Kind,string? Player,string? Other,string? State=null,NativeBanSync.Report? Native=null);

    internal static bool EventKind(string kind)=>kind is "join" or "leave" or "death" or "kill" or "role" or "team" or "zone"
        or "admin" or "invulnerable" or "round" or "warhead" or "decontamination" or "power" or "native_ban";

    internal static bool StateValid(string kind,string state)=>kind switch
    {
        "round"=>state is "unavailable" or "waiting" or "started",
        "warhead"=>state is "unavailable" or "sync" or "enabled" or "disabled" or "restarting" or "active" or "detonated",
        "decontamination"=>state is "unavailable" or "sync" or "preparing" or "started" or "evacuating" or "closed" or "locked" or "disabled",
        "power"=>state=="unavailable"||int.TryParse(state,NumberStyles.None,CultureInfo.InvariantCulture,out var active)&&active is >=0 and <=128,
        _=>false
    };

    public static void Map(WebApplication app,NpgsqlDataSource db)
    {
        app.MapPost("/node/{id:guid}/events",async(HttpContext context,Guid id,JsonElement body)=>{
            var token=ProcessRoutes.NodeToken(context);
            if(token==null)return Results.Unauthorized();
            if(body.ValueKind!=JsonValueKind.Object || !body.TryGetProperty("boot",out var field) || !field.TryGetGuid(out var boot) ||
                !body.TryGetProperty("events",out var entries) || entries.ValueKind!=JsonValueKind.String || entries.GetString() is not string raw || raw.Length>12000)
                return Results.BadRequest();
            await using var connection=await db.OpenConnectionAsync();
            await using var transaction=await connection.BeginTransactionAsync();
            if((await Query(connection,"""
                SELECT 1 FROM station_node_credential n JOIN station_server s ON s.id=n.server_id
                WHERE n.server_id=@p0 AND n.token_hash=@p1 AND s.game_kind='classified'
                FOR SHARE OF n
                """,id,Digest(token))).Count==0)return Results.Unauthorized();
            var lines=raw.Split('\n',StringSplitOptions.RemoveEmptyEntries);
            if(lines.Length is <1 or >64)return Results.BadRequest();
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var events=new List<GameEvent>();
            foreach(var line in lines){
                var entry=Parse(line.Split('\t'),now-7*86400,now+30);
                if(entry==null)return Results.BadRequest();
                events.Add(entry);
            }
            await Save(connection,id,boot,events);
            await transaction.CommitAsync();
            return Results.NoContent();
        });
    }

    internal static GameEvent? Parse(string[] p,long oldest,long latest)
    {
        if(p.Length is not (6 or 7)||p[0]!="E"||!long.TryParse(p[1],out long index)||index<=0||!long.TryParse(p[2],out long at)||at<oldest||at>latest)
            return null;
        if(p.Length==7)
        {
            var member=EventPlayer(p[4]);
            if(member!=null && p[5]=="-")
            {
                if(p[3]=="native_ban")
                    return NativeBanSync.Parse(p[6],at) is {} report
                        ?new(index,at,p[3],member,null,report.Description,report):null;
                if(p[3] is "admin" or "invulnerable" && p[6] is "on" or "off")
                    return new(index,at,p[3],member,null,p[6]);
                if(p[3]=="zone" && p[6] is "light" or "heavy" or "entrance")
                    return new(index,at,p[3],member,null,p[6]);
            }
            if(member!=null && p[3] is "role" or "team" or "kill" or "death" && p[6].Length<=64)
            {
                var target=EventPlayer(p[5]);
                bool valid=p[3] switch
                {
                    "kill"=>target!=null && target!=member,
                    "death"=>p[5]=="-" || target==member,
                    _=>p[5]=="-"
                };
                if(!valid)return null;
                try{
                    var text=new System.Text.UTF8Encoding(false,true).GetString(Convert.FromBase64String(p[6]));
                    return !string.IsNullOrWhiteSpace(text)&&text.Length<=48&&!text.Any(char.IsControl)
                        ?new(index,at,p[3],member,target,text):null;
                }catch(FormatException){return null;}catch(System.Text.DecoderFallbackException){return null;}
            }
            return p[4]=="-"&&p[5]=="-"&&StateValid(p[3],p[6])?new(index,at,p[3],null,null,p[6]):null;
        }
        if(p[3] is not("join" or "leave" or "death" or "kill")||EventPlayer(p[4]) is not string player)
            return null;
        var other=EventPlayer(p[5]);
        if(p[3] is "join" or "leave" && p[5]!="-")return null;
        return p[5]=="-"||other!=null?new(index,at,p[3],player,other):null;
    }

    internal static async Task Save(NpgsqlConnection connection,Guid server,Guid boot,List<GameEvent> events)
    {
        var inserted=await Query(connection,"""
            WITH added AS (
            INSERT INTO station_game_event(server_id,boot,ordinal,at,kind,player,other_player,state)
            SELECT @p0,@p1,e.ordinal,to_timestamp(e.at),e.kind,e.player,e.other,e.state
            FROM unnest(@p2::bigint[],@p3::bigint[],@p4::text[],@p5::text[],@p6::text[],@p7::text[]) AS e(ordinal,at,kind,player,other,state)
            ON CONFLICT(server_id,boot,ordinal) DO NOTHING RETURNING ordinal,player,other_player,at,kind
            ), activity AS (
            INSERT INTO station_player_activity AS a(server_id,player,first_seen,last_seen)
            SELECT @p0,uid,min(at),max(at) FROM added
            CROSS JOIN LATERAL unnest(ARRAY[player,other_player]) AS participant(uid)
            WHERE uid IS NOT NULL AND kind<>'native_ban' GROUP BY uid ORDER BY uid
            ON CONFLICT(server_id,player) DO UPDATE SET first_seen=least(a.first_seen,excluded.first_seen),
                last_seen=greatest(a.last_seen,excluded.last_seen)
            )
            SELECT ordinal FROM added WHERE kind='native_ban' ORDER BY ordinal
            """,server,boot,events.Select(e=>e.Index).ToArray(),events.Select(e=>e.At).ToArray(),events.Select(e=>e.Kind).ToArray(),
                events.Select(e=>e.Player).ToArray(),events.Select(e=>e.Other).ToArray(),events.Select(e=>e.State).ToArray());
        foreach(var row in inserted){
            var e=events.First(item=>item.Index==(long)row["ordinal"]!);
            if(e.Native is not {} report)continue;
            var status=await NativeBanSync.Apply(connection,server,e.Player!,e.At,report);
            await Query(connection,"UPDATE station_game_event SET state=@p3 WHERE server_id=@p0 AND boot=@p1 AND ordinal=@p2",
                server,boot,e.Index,report.Description+" · "+status);
        }
    }

    static string? EventPlayer(string value)=>
        long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out long uid)&&uid>0
            ? uid.ToString(CultureInfo.InvariantCulture)+"@classified" : null;
}
