// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using SkiaSharp;
using static Store;

static class GlobalBans
{
    public static void AllowEvidenceBody(HttpContext h)
    {
        var limit=h.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if(limit is { IsReadOnly:false })limit.MaxRequestBodySize=28*1024*1024;
    }

    public static async Task<JsonElement> ReadAppeal(HttpContext h)
    {
        AllowEvidenceBody(h);
        try{
            var body=await JsonSerializer.DeserializeAsync<JsonElement>(h.Request.Body,cancellationToken:h.RequestAborted);
            if(body.ValueKind==JsonValueKind.Object)return body;
        }catch(JsonException){}
        throw new Problem(400,"无效的申诉内容");
    }

    public static (byte[][] Images,string[] Hashes) AppealFiles(JsonElement body)
    {
        if(!body.TryGetProperty("screenshots",out _)&&!body.TryGetProperty("screenshot",out _))
            return (Array.Empty<byte[]>(),Array.Empty<string>());
        var images=Screenshots(body);
        foreach(var image in images)VerifyImage(image);
        return (images,images.Select(x=>Convert.ToHexString(SHA256.HashData(x))).ToArray());
    }

    static byte[][] Screenshots(JsonElement b)
    {
        if(b.ValueKind!=JsonValueKind.Object)throw new Problem(400,"需要 JSON 对象");
        var images=new List<byte[]>();
        if(b.TryGetProperty("screenshots",out var files)){
            if(b.TryGetProperty("screenshot",out _)||files.ValueKind!=JsonValueKind.Array||files.GetArrayLength() is <1 or >10)
                throw new Problem(400,"请上传 1 至 10 张截图");
            foreach(var file in files.EnumerateArray())images.Add(Decode(file));
        }else if(b.TryGetProperty("screenshot",out var single))images.Add(Decode(single));
        else throw new Problem(400,"请上传证据截图");
        return images.ToArray();

        static byte[] Decode(JsonElement item){
            if(item.ValueKind!=JsonValueKind.String||!item.TryGetBytesFromBase64(out var bytes))throw new Problem(400,"截图编码无效");
            if(bytes.Length is 0 or > 2097152)throw new Problem(400,"每张截图限 2 MiB");
            return bytes;
        }
    }

    public static async Task<object> Submit(NpgsqlConnection c,Guid server,Guid actor,string role,JsonElement b,string? ip,bool direct=false)
    {
        Guid? local=direct?null:Input.Id(b,"localBanId");
        var request=Input.Id(b,"requestId");
        var description=Input.Text(b,"description");var note=Input.Text(b,"note",1000,false);
        int? seconds=Duration(b);
        var source=(await Query(c,"SELECT game_kind,translate FROM station_server WHERE id=@p0 AND retired_at IS NULL",server)).SingleOrDefault()
            ??throw new Problem(404,"请选择有效的来源服");
        var game=(string)source["game_kind"]!;
        string player=direct?PlayerIdentity.ForGame(Input.Text(b,"player",128),game):"";
        var images=Screenshots(b);
        var hashes=images.Select(x=>Convert.ToHexString(SHA256.HashData(x))).ToArray();
        var previous=(await Query(c,"""
            SELECT id,source_ban,description,note,suggested_seconds,evidence_hash,extra_hashes,player,
                (SELECT id FROM station_penalty WHERE proposal_id=p.id) AS ban
            FROM station_proposal p WHERE server_id=@p0 AND submitter=@p1 AND request_id=@p2
            """,server,actor,request)).SingleOrDefault();
        if(previous!=null){
            if(!Equals(previous["source_ban"],local)||!Equals(previous["description"],description)||!Equals(previous["note"],note)
                ||!Equals(previous["suggested_seconds"],seconds)||!Equals(previous["evidence_hash"],hashes[0])
                ||!((string[])previous["extra_hashes"]!).SequenceEqual(hashes.Skip(1))||direct&&!Equals(previous["player"],player))
                throw new Problem(409,"请求编号已被其他提案使用");
            return new{id=previous["id"],ban=previous["ban"]};
        }
        if(direct){
            if((await Query(c,"""
                SELECT 1 FROM station_penalty b JOIN station_server s ON s.id=b.server_id
                WHERE b.player=@p0 AND s.game_kind=@p1 AND b.proposal_id IS NOT NULL AND b.kind='ban'
                 AND b.revoked IS NULL AND (b.expires IS NULL OR b.expires>now())
                """,player,game)).Count!=0)throw new Problem(409,"该玩家已有生效中的全局封禁");
        }else{
            var penalty=(await Query(c,"SELECT player FROM station_penalty WHERE id=@p0 AND server_id=@p1 AND kind='ban' AND proposal_id IS NULL AND ban_group_id IS NULL AND revoked IS NULL AND (expires IS NULL OR expires>now())",local,server)).SingleOrDefault()??throw new Problem(409,"需要本服仍有效的本地封禁");
            if((await Query(c,"SELECT 1 FROM station_server WHERE id=@p0 AND last_poll>now()-interval '30 seconds'",server)).Count==0)throw new Problem(409,"来源节点离线");
            if((await Query(c,"SELECT 1 FROM station_server WHERE id=@p0 AND @p1=ANY(applied_bans) AND acknowledged_at>now()-interval '30 seconds'",server,local)).Count==0)throw new Problem(409,"等待游戏插件确认本服封禁已加载");
            player=(string)penalty["player"]!;
            if((await Query(c,"SELECT 1 FROM station_proposal WHERE server_id=@p0 AND player=@p1 AND created>now()-interval '10 minutes' AND status<>'Rejected'",server,player)).Count>0)throw new Problem(429,"同服同玩家已有近期提案");
        }
        var recent=(await Query(c,"SELECT count(*) AS n FROM station_proposal WHERE submitter=@p0 AND created>now()-interval '10 minutes'",actor)).Single();
        if((long)recent["n"]!>=10)throw new Problem(429,"提案过于频繁");
        var mimes=images.Select(VerifyImage).ToArray();
        var history=await Query(c,"""
            SELECT p.id,p.server_id,s.name AS server_name,p.kind,p.original,p.english,p.at,p.expires,p.revoked,
                   p.proposal_id,p.ban_group_id,a.name AS actor_name
            FROM station_visible_penalty p JOIN station_server s ON s.id=p.server_id LEFT JOIN station_account a ON a.id=p.actor
            WHERE p.player=@p0 ORDER BY p.at DESC
            """,player);
        var proposals=await Query(c,"SELECT id,server_id,status,created,reviewed FROM station_proposal WHERE player=@p0 ORDER BY created DESC",player);
        var events=Equals(game,"classified")?await LogQueries.Evidence(c,server,player):null;
        string logStatus=events==null?"pending":events.Count==0?"empty":"reported_events";
        var id=Guid.NewGuid();
        await Query(c,"""
            INSERT INTO station_proposal(id,request_id,server_id,source_ban,player,submitter,description,suggested_seconds,note,
                evidence_hash,evidence,evidence_mime,history_snapshot,log_status,game_log,extra_images,extra_mimes,extra_hashes,status,reviewed)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12::jsonb,@p13,@p14::jsonb,@p15,@p16,@p17,
                CASE WHEN @p18 THEN 'Approved' ELSE 'Pending' END,CASE WHEN @p18 THEN now() END)
            """,id,request,server,local,player,actor,description,seconds,note,hashes[0],images[0],mimes[0],JsonSerializer.Serialize(new{history,proposals}),
            logStatus,JsonSerializer.Serialize(events),images[1..],mimes[1..],hashes[1..],direct);
        Guid? ban=direct?await Issue(c,server,actor,player,description,seconds,(bool)source["translate"]!,id,""):null;
        await Audit(c,server,actor.ToString(),role,"evidence.upload",player,description,null,new{proposal=id,hashes,mimes,bytes=images.Select(x=>x.Length)},ip);
        await Audit(c,server,actor.ToString(),role,direct?"global.direct":"proposal.submit",player,description,null,new{id,local,seconds,note,hashes,ban},ip);
        return new{id,ban};
    }

    static async Task<Guid> Issue(NpgsqlConnection c,Guid server,Guid actor,string player,string original,int? seconds,bool translate,Guid id,string custom)
    {
        var ban=Guid.NewGuid();
        await Query(c,"""
                INSERT INTO station_penalty(id,server_id,actor,request_id,player,kind,original,expires,translation_status,proposal_id,custom_message)
                VALUES(@p0,@p1,@p2,@p3,@p4,'ban',@p5,now()+@p6::integer*interval '1 second',@p7,@p8,@p9)
                """,ban,server,actor,Guid.NewGuid(),player,original,seconds,translate?"pending":"off",id,custom==""?null:custom);
        return ban;
    }

    static string VerifyImage(byte[] bytes)
    {
        try{
            bool png=bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10});
            if(!png&&!bytes.AsSpan().StartsWith(new byte[]{255,216,255}))throw new Problem(400,"仅支持 PNG、JPEG 截图");
            using var stream=new SKMemoryStream(bytes);
            using var codec=SKCodec.Create(stream)??throw new Problem(400,"截图无法识别");
            var info=codec.Info;
            if(codec.EncodedFormat!=(png?SKEncodedImageFormat.Png:SKEncodedImageFormat.Jpeg))throw new Problem(400,"截图格式不匹配");
            if(info.Width<1||info.Height<1||(long)info.Width*info.Height>8000000||info.Width>8192||info.Height>8192)throw new Problem(400,"截图尺寸过大");
            using var image=new SKBitmap(new SKImageInfo(info.Width,info.Height,SKColorType.Bgra8888,SKAlphaType.Premul));
            if(codec.GetPixels(image.Info,image.GetPixels())!=SKCodecResult.Success)throw new Problem(400,"截图不完整或无法解码");
            return png?"image/png":"image/jpeg";
        }catch(Exception e) when(e is not Problem and not OutOfMemoryException){throw new Problem(400,"截图损坏或无法解码");}
    }
    public static async Task<bool> Reviewer(NpgsqlConnection c,Guid actor)=>(await Query(c,"SELECT 1 FROM station_reviewer WHERE account_id=@p0",actor)).Count==1;
    static int? Duration(JsonElement b){
        if(!b.TryGetProperty("seconds",out var value))throw new Problem(400,"请指定期限，永久为 null");
        if(value.ValueKind==JsonValueKind.Null)return null;
        if(value.ValueKind!=JsonValueKind.Number||!value.TryGetInt32(out int seconds)||seconds<=0)throw new Problem(400,"期限必须为正整数秒");
        return seconds;
    }
    public static async Task<object> Review(NpgsqlConnection c,Guid actor,JsonElement b,string? ip)
    {
        var id=Input.Id(b,"proposalId");var action=Input.Text(b,"action");
        var reason=action=="reject"?Input.Text(b,"reason"):Input.AuditNote(b);
        var p=(await Query(c,"SELECT id,source_ban,server_id,player,submitter,status,description,suggested_seconds,assigned_to,assigned_until>now() AS claimed FROM station_proposal WHERE id=@p0 FOR UPDATE",id)).SingleOrDefault()??throw new Problem(404,"提案不存在");
        if(!Equals(p["status"],"Pending"))throw new Problem(409,"已有裁决");
        if(p["claimed"] is true&&!Equals(p["assigned_to"],actor))throw new Problem(409,"该提案已由其他审核员领取");
        if(Equals(p["submitter"],actor))throw new Problem(403,"不能审核本人提案");
        var server=(Guid)p["server_id"]!;var player=(string)p["player"]!;
        Guid? ban=null;
        if(action=="approve"){
            if((await Query(c,"SELECT 1 FROM station_penalty WHERE id=@p0 AND proposal_id IS NULL AND revoked IS NULL AND (expires IS NULL OR expires>now()) FOR UPDATE",p["source_ban"])).Count==0)throw new Problem(409,"本地依据已撤销或到期");
            var source=(await Query(c,"SELECT translate FROM station_server WHERE id=@p0",server)).Single();
            int? seconds=Duration(b);var original=Input.Text(b,"original");
            string custom=Input.Text(b,"custom",1000,false);
            ban=await Issue(c,server,actor,player,original,seconds,(bool)source["translate"]!,id,custom);
        }else if(action!="reject")throw new Problem(400,"未知裁决");
        var status=action=="approve"?"Approved":"Rejected";
        await Query(c,"UPDATE station_proposal SET status=@p0,reviewer=@p1,review_comment=@p2,reviewed=now() WHERE id=@p3",status,actor,reason,id);
        var official=ban==null?null:(await Query(c,"SELECT id,original,expires,custom_message FROM station_penalty WHERE id=@p0",ban)).Single();
        await Audit(c,server,actor.ToString(),"reviewer","proposal."+action,player,reason,p,new{id,status,official},ip);
        return new{id,status,ban};
    }
}



