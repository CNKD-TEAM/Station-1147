// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text;
using Npgsql;
using static Store;

sealed class TranslationWorker(NpgsqlDataSource db,QwenTranslation cloud,ILogger<TranslationWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try{if(await ProcessOne(stop))continue;}
            catch(OperationCanceledException) when(stop.IsCancellationRequested){return;}
            catch(Exception e){logger.LogWarning("翻译任务未完成，稍后重试。类型 {Type}",e.GetType().Name);}
            await Task.Delay(1500,stop);
        }
    }
    async Task<bool> ProcessOne(CancellationToken stop)
    {
        var lease=Guid.NewGuid();
        await using var c=await db.OpenConnectionAsync(stop);
        var task=(await Query(c,"""
            UPDATE station_penalty SET lease=@p0,lease_until=now()+interval '30 seconds'
            WHERE id=(SELECT id FROM station_penalty WHERE translation_status='pending'
                AND (lease_until IS NULL OR lease_until<now()) ORDER BY at LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING id,server_id,player,original
            """,lease)).SingleOrDefault();
        if(task==null)return false;
        string? english=null;
        string original=(string)task["original"]!;
        bool needed=original.EnumerateRunes().Any(r=>r.Value is
            >=0x3400 and <=0x9fff or >=0xf900 and <=0xfaff or >=0x20000 and <=0x323af);
        string? failure=null;
        if(needed)try{
            var text=await cloud.Run(original,"zh","en",stop);
            if(text!=original.Trim()&&text.Any(char.IsAsciiLetter))english=text;
            else failure="未返回英文译文";
        }catch(Problem e){failure=e.Message;}
        catch(Exception e)when(!stop.IsCancellationRequested){failure=e.GetType().Name;}
        if(failure!=null)logger.LogWarning("自动翻译失败 {Category}，处罚记录 {Id}",failure,task["id"]);
        await using var tx=await c.BeginTransactionAsync(stop);
        string status=!needed?"off":english==null?"failed":"done";
        var changed=await Query(c,"UPDATE station_penalty SET english=@p0,translation_status=@p1,lease=NULL,lease_until=NULL WHERE id=@p2 AND lease=@p3 RETURNING id",english,status,task["id"],lease);
        if(changed.Count==1)await Audit(c,(Guid)task["server_id"]!,"translation-worker","system",needed?"translation."+status:"translation.skipped",(string)task["player"]!,"机器翻译结果",null,new{id=task["id"],original,english,status,failure},null);
        await tx.CommitAsync(stop);return true;
    }
}
