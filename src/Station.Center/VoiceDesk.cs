// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text;
using System.Text.Json;
using Npgsql;
using static Store;
using static PluginMarket;

// Active audio exists only in this center process. No samples go into logs or SQL.
static class VoiceDesk
{
    static readonly object Gate=new();
    static readonly Dictionary<Guid,StreamState> Streams=new();
    static readonly Dictionary<Guid,DateTime> Throttle=new();
    sealed class StreamState
    {
        public Guid Job=Guid.NewGuid(),Actor;
        public MemoryStream Audio=new();
        public DateTime Start=DateTime.UtcNow,Last=DateTime.UtcNow;
        public string Mode="";
        public bool Complete;
        public Dictionary<Guid,int> Heard=new();
        public Dictionary<Guid,int> Delivered=new();
        public bool Expired=>DateTime.UtcNow>Start.AddSeconds(Complete?Audio.Length/8000.0+6:64)
            ||!Complete&&DateTime.UtcNow>Last.AddSeconds(4);
    }
    public static void Drop(Guid server){lock(Gate)Streams.Remove(server);}
    public static void Map(WebApplication app,RouteGroupBuilder routes)
    {
        routes.MapPost("/voice",Manage);
        app.MapPost("/node/{id:guid}/voice",Pull);
        var timer=new Timer(_=>{lock(Gate){
            foreach(var p in Streams.Where(e=>e.Value.Expired).ToArray())Streams.Remove(p.Key);
            foreach(var k in Throttle.Where(e=>e.Value<DateTime.UtcNow.AddMinutes(-1)).Select(e=>e.Key).ToArray())Throttle.Remove(k);
        }},null,30000,30000);
        app.Lifetime.ApplicationStopping.Register(()=>timer.Dispose());
    }
    static byte[] Read(JsonElement b,int limit)
    {
        if(!b.TryGetProperty("data",out var value)||value.ValueKind!=JsonValueKind.String||
           !value.TryGetBytesFromBase64(out var bytes)||bytes.Length==0||bytes.Length>limit)
            throw new Problem(400,"音频为空、超长或格式不正确");
        return bytes;
    }
    static async Task<IResult> Manage(HttpContext h,JsonElement b)
    {
        var account=User(h);string action=Input.Text(b,"action",16);
        var source=Input.Id(b,"server");
        var ids=new HashSet<Guid>{source};
        if(b.TryGetProperty("servers",out var array)){
            if(array.ValueKind!=JsonValueKind.Array||array.GetArrayLength()>32)throw new Problem(400,"一次最多选择 32 服");
            foreach(var i in array.EnumerateArray()){
                if(i.ValueKind!=JsonValueKind.String||!i.TryGetGuid(out var id))throw new Problem(400,"无效的广播目标");
                ids.Add(id);
            }
        }
        if(ids.Count>32)throw new Problem(400,"一次最多选择 32 服");
        var rows=(await Scope(h)).Where(r=>ids.Contains((Guid)r["id"]!)&&r["allowed"] is true&&r["installed"] is true).ToArray();
        string mode=action is "chunk" or "finish"?"live":action is "status"?"view":action=="stop"?"stop":Input.Text(b,"mode",12);
        if(action is not ("prepare" or "start" or "chunk" or "finish" or "status" or "stop")||
            (action is "prepare" or "start")&&mode is not ("file" or "speech" or "record" or "live"))
            throw new Problem(400,"不支持的语音操作");
        if(rows.Length!=ids.Count||rows.Any(r=>r["pending"] is true||r["grants"] is not string[] g||!g.Contains("view")||!g.Contains(mode)))
            throw new Problem(403,"插件未启用或当前管理组缺少目标服的广播权限");
        if(action=="status"){
            lock(Gate)return Results.Ok(new{rows=rows.Select(r=>{
                Guid id=(Guid)r["id"]!;Streams.TryGetValue(id,out var s);
                return new{id,connected=r["connected"],listeners=r["connected"] is true?r["listeners"]:0,online=r["online"],
                    active=s!=null&&!s.Expired,job=s?.Job,started=s?.Heard.GetValueOrDefault(id)??0,
                    delivered=s?.Delivered.GetValueOrDefault(id)??0};
            }).ToArray()});
        }
        if(action=="prepare"){
            if(mode=="live")throw new Problem(400,"实时语音不需要预处理");
            lock(Gate){
                if(Throttle.GetValueOrDefault(account.Id)>DateTime.UtcNow)throw new Problem(429,"请稍等再试");
                Throttle[account.Id]=DateTime.UtcNow.AddSeconds(1);
            }
            var pcm=await VoiceAudio.Prepare(mode=="speech"?Input.Text(b,"text",180):null,mode=="speech"?null:Read(b,2097152),h.RequestAborted);
            return Results.Ok(new{data=pcm,rate=8000});
        }
        if(action=="start"&&rows.Any(r=>r["connected"] is not true||Convert.ToInt32(r["listeners"])<1))
            throw new Problem(409,"目标服未连接或没有加载接收插件的玩家，请重新选择");
        var frames=action=="start"&&mode!="live"||action=="chunk"?VoiceAudio.Encode(Read(b,action=="chunk"?32000:960000)):Array.Empty<byte>();
        if(action=="start"&&mode!="live"&&frames.Length<400)throw new Problem(400,"录音时间过短");
        Guid job=action=="start"?Guid.NewGuid():Input.Id(b,"job");
        if(action is "start" or "stop"){
            await using var tx=await Db(h).BeginTransactionAsync();
            foreach(var id in ids)await Audit(Db(h),id,account.Id.ToString(),account.Role,"voice."+action,job.ToString(),
                action=="start"?"请求语音广播":"请求停止广播",null,new{mode,samples=frames.Length},h.Connection.RemoteIpAddress?.ToString());
            await tx.CommitAsync();
        }
        lock(Gate){
            if(action=="start"){
                if(ids.Any(id=>Streams.TryGetValue(id,out var old)&&!old.Expired))throw new Problem(409,"已有广播，请等待完成或先停止");
                if(Streams.Values.Distinct().Count(x=>!x.Expired)>=64)throw new Problem(429,"当前广播过多，请稍后再试");
                var state=new StreamState{Actor=account.Id,Mode=mode,Job=job,Complete=mode!="live"};
                state.Audio.Write(frames);foreach(var id in ids)Streams[id]=state;
                return Results.Ok(new{job,offset=frames.Length});
            }
            if(ids.Any(id=>!Streams.TryGetValue(id,out var s)||s.Job!=job||s.Expired))
                throw new Problem(409,"原广播已结束或已变更");
            if(action=="stop"){foreach(var id in ids)Streams.Remove(id);return Results.Ok(new{stopped=true});}
            var active=Streams[source];
            if(active.Actor!=account.Id||active.Complete||active.Mode!="live"||
                Streams.Any(p=>p.Value==active&&!ids.Contains(p.Key)))throw new Problem(403,"广播目标或发起人不一致");
            if(action=="finish")active.Complete=true;
            else{
                if(!b.TryGetProperty("offset",out var o)||o.ValueKind!=JsonValueKind.Number||!o.TryGetInt32(out var offset)||offset!=active.Audio.Length)
                    throw new Problem(409,"语音片段次序错误");
                if(active.Audio.Length+frames.Length>480000||active.Audio.Length+frames.Length>(DateTime.UtcNow-active.Start).TotalSeconds*8000+16000)
                    throw new Problem(400,"本次喊话超过时长或发送过快");
                active.Audio.Write(frames);active.Last=DateTime.UtcNow;
            }
            return Results.Ok(new{job,offset=active.Audio.Length});
        }
    }
    static async Task<IResult> Pull(HttpContext h,Guid id,NpgsqlDataSource db)
    {
        h.Response.Headers.CacheControl="no-store";
        var token=ProcessRoutes.NodeToken(h);
        if(token==null||PluginDescriptor.Voice==null)return Results.Unauthorized();
        if(h.Request.ContentLength is null or >100)return Results.BadRequest();
        using var reader=new StreamReader(h.Request.Body,Encoding.ASCII);
        var parts=(await reader.ReadToEndAsync()).Split('|');
        if(parts.Length!=4||!Guid.TryParse(parts[0],out var current)||!int.TryParse(parts[1],out var cursor)||cursor is <0 or >480000||
           !int.TryParse(parts[2],out var listeners)||listeners is <0 or >2048||!int.TryParse(parts[3],out var playing)||playing<0||playing>listeners)
            return Results.BadRequest();
        await using var c=await db.OpenConnectionAsync();
        var ok=await Query(c,"""
            UPDATE station_extension e SET version=@p2,heartbeat=now(),listeners=@p3,
              token_hash=@p1,staged_hash=CASE WHEN staged_hash=@p1 THEN NULL ELSE staged_hash END
            WHERE server_id=@p0 AND plugin='voice' AND station_operable(@p0) AND station_market_allowed(@p0,'voice')
              AND EXISTS(SELECT FROM station_server s WHERE s.id=@p0 AND s.retired_at IS NULL AND s.game_kind='classified')
              AND (token_hash=@p1 OR (staged_hash=@p1 AND staged_until>now()))
              AND NOT EXISTS(SELECT FROM station_plugin_requirement q WHERE q.server_id=@p0 AND q.verified IS NULL AND q.source<>'owner')
            RETURNING server_id
            """,id,Digest(token),PluginMarket.Version,listeners);
        if(ok.Count==0)return Results.Unauthorized();
        lock(Gate){
            if(!Streams.TryGetValue(id,out var s)||s.Expired)return Results.Text(current==Guid.Empty?"idle":"stop");
            if(current!=s.Job)cursor=0;
            if(cursor>s.Audio.Length)return Results.Text("stop");
            s.Delivered[id]=cursor;
            if(current==s.Job)s.Heard[id]=Math.Max(s.Heard.GetValueOrDefault(id),playing);
            int available=Math.Min((int)s.Audio.Length,(int)((DateTime.UtcNow-s.Start).TotalSeconds*8000)+8000);
            int n=Math.Min(4000,available-cursor);
            if(n<=0||n<4000&&!s.Complete)return Results.Text("wait");
            return Results.Text(s.Job+"|"+cursor+"|"+Convert.ToBase64String(s.Audio.GetBuffer(),cursor,n));
        }
    }
}
