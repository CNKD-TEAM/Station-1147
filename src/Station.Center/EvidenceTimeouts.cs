// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using static Store;

sealed class EvidenceTimeouts(NpgsqlDataSource db,ILogger<EvidenceTimeouts> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(15));
        while(await timer.WaitForNextTickAsync(stop)){
            try{
                await using var c=await db.OpenConnectionAsync(stop);
                await using var tx=await c.BeginTransactionAsync(stop);
                var rows=await Query(c,"""
                    UPDATE station_proposal p SET log_status=CASE WHEN s.last_poll IS NULL OR s.last_poll<now()-interval '30 seconds' THEN 'node_offline' ELSE 'timeout' END
                    FROM station_server s WHERE p.server_id=s.id AND p.log_status='pending' AND p.created<=now()-interval '2 minutes'
                    RETURNING p.id,p.server_id,p.player,p.log_status
                    """);
                foreach(var row in rows)await Audit(c,(Guid)row["server_id"]!,"evidence-worker","system","proposal.logs.failed",(string)row["player"]!,"来源日志采集未完成",null,row,null);
                var retention=(await SiteSettings.Policy(c)).EvidenceRetentionDays;
                if(retention>0)await ExpireScreenshots(c,retention);
                await tx.CommitAsync(stop);
            }catch(Exception e) when(!stop.IsCancellationRequested){logger.LogWarning("日志采集超时检查稍后重试 {Type}",e.GetType().Name);}
        }
    }

    static async Task ExpireScreenshots(NpgsqlConnection c,int days)
    {
        await Query(c,"""
            UPDATE station_appeal SET screenshots='{}' WHERE id IN (
                SELECT id FROM station_appeal WHERE status='closed' AND cardinality(screenshots)>0
                  AND handled_at < now()-@p0*interval '1 day' ORDER BY handled_at LIMIT 25 FOR UPDATE SKIP LOCKED)
            """,days);
        var expired=await Query(c,"""
            WITH due AS (
                SELECT p.id FROM station_proposal p
                WHERE p.status IN ('Approved','Rejected') AND p.evidence IS NOT NULL
                  AND p.reviewed < now()-@p0*interval '1 day'
                  AND NOT EXISTS (
                      SELECT 1 FROM station_penalty b JOIN station_appeal a ON a.penalty_id=b.id
                      WHERE b.proposal_id=p.id AND a.status='pending')
                ORDER BY p.reviewed LIMIT 25 FOR UPDATE SKIP LOCKED
            )
            UPDATE station_proposal p SET evidence=NULL,extra_images='{}',evidence_removed_at=now()
            FROM due WHERE p.id=due.id
            RETURNING p.id,p.server_id,p.player,p.evidence_hash,p.evidence_removed_at
            """,days);
        foreach(var item in expired)
            await Audit(c,(Guid)item["server_id"]!,"evidence-worker","system","evidence.expire",
                (string)item["player"]!,$"已裁决提案截图保留期 {days} 天届满",null,item,null);
    }
}
