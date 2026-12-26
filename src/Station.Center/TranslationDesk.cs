// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

static class TranslationDesk
{
    static readonly SemaphoreSlim Manual=new(3),Settings=new(1);
    static readonly Dictionary<Guid,int> Calls=new();
    static long minute;
    static WorkspacePrincipal Actor(HttpContext h)=>(WorkspacePrincipal)h.Items["workspace"]!;
    static NpgsqlConnection Db(HttpContext h)=>(NpgsqlConnection)h.Items["connection"]!;
    public static IResult Languages(HttpContext h,QwenTranslation cloud)
    {
        var admin=Actor(h).Platform;
        var config=cloud.Current();
        return Results.Ok(new{languages=QwenTranslation.Languages,model=QwenTranslation.Model,
            configured=config!=null,admin,editable=admin&&cloud.CanSave,workspace=admin?config?.Workspace:null});
    }
    static void Limit(Guid id)
    {
        lock(Calls){
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds()/60;
            if(now!=minute){Calls.Clear();minute=now;}
            var count=Calls.GetValueOrDefault(id);
            if(count>=10||Calls.Values.Sum()>=60)throw new Problem(429,"本分钟试译次数已满，稍后可继续");
            Calls[id]=count+1;
        }
    }
    public static async Task<IResult> Translate(HttpContext h,JsonElement body,QwenTranslation cloud)
    {
        var source=Input.Text(body,"source",8);
        var target=Input.Text(body,"target",8);
        var text=Input.Text(body,"text",1000);
        var actor=Actor(h);
        Limit(actor.Id);
        if(!Manual.Wait(0))throw new Problem(429,"翻译服务正忙，请稍后重试");
        try{
            var translatedText=await cloud.Run(text,source,target,h.RequestAborted);
            await Audit(Db(h),null,actor.Id.ToString(),actor.Role,"translation.manual",null,"多语言翻译",null,
                new{source,target,length=text.Length},h.Connection.RemoteIpAddress?.ToString());
            return Results.Ok(new{translatedText});
        }finally{Manual.Release();}
    }
    public static async Task<IResult> Configure(HttpContext h,JsonElement body,QwenTranslation cloud)
    {
        var actor=Actor(h);
        if(!actor.Platform)throw new Problem(403,"仅中心平台管理员可以配置云翻译");
        if(!cloud.CanSave)throw new Problem(409,"此中心由运维环境管理密钥");
        var incoming=new QwenTranslation.Credentials{Key=Input.Text(body,"key",256).Trim(),
            Workspace=Input.Text(body,"workspace",64,false).Trim()};
        Limit(actor.Id);
        if(!Settings.Wait(0))throw new Problem(409,"其他管理员正在配置，请稍后重试");
        try{
            var result=await cloud.Run("你好","zh","en",h.RequestAborted,incoming);
            if(!result.Any(char.IsAsciiLetter))throw new Problem(502,"试译未返回英文，已保留原配置");
            var c=Db(h);
            await Audit(c,null,actor.Id.ToString(),actor.Role,"translation.verified",null,"百炼试译通过，申请更新配置",
                null,new{model=QwenTranslation.Model},h.Connection.RemoteIpAddress?.ToString());
            cloud.Save(incoming);
            await Audit(c,null,actor.Id.ToString(),actor.Role,"translation.configure",null,"已更新百炼翻译配置",
                null,new{model=QwenTranslation.Model},h.Connection.RemoteIpAddress?.ToString());
            return Results.Ok(new{translatedText=result});
        }finally{Settings.Release();}
    }

    public static async Task<IResult> Retry(HttpContext h,Guid server,QwenTranslation cloud)
    {
        var actor=Actor(h);
        var c=Db(h);
        await using var tx=await c.BeginTransactionAsync();
        if(actor.Role!="owner"||await WorkspaceAdmin.ServerAccess(c,actor,server,"penalties",true)==null)
            throw new Problem(403,"只能补译自己逻辑服的记录");
        Guid? single=null;
        if(h.Request.Query.TryGetValue("penaltyId",out var raw)){
            if(!Guid.TryParse(raw.ToString(),out var id))throw new Problem(400,"处罚记录编号无效");
            single=id;
        }
        if((await Query(c,"SELECT id FROM station_server WHERE id=@p0 AND translate AND retired_at IS NULL FOR SHARE",server)).Count==0)
            throw new Problem(409,"请先在本服的处罚模板中开启自动翻译");
        if(cloud.Current()==null)throw new Problem(503,"中心尚未配置百炼翻译");
        var records=await Query(c,"""
            UPDATE station_penalty SET translation_status='pending',lease=NULL,lease_until=NULL
            WHERE id IN (SELECT id FROM station_penalty WHERE server_id=@p0 AND translation_status='failed'
                AND english IS NULL AND (@p1::uuid IS NULL OR id=@p1)
                ORDER BY (revoked IS NULL AND (expires IS NULL OR expires>now())) DESC,at DESC,id
                LIMIT 20 FOR UPDATE SKIP LOCKED)
            RETURNING id
            """,server,single);
        await Audit(c,server,actor.Id.ToString(),actor.Role,"translation.retry",server.ToString(),"补译本服处罚理由",
            null,new{ids=records.Select(r=>r["id"])},h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{queued=records.Count});
    }
}
