// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

static class PlatformAlerts
{
    public static void Map(RouteGroupBuilder workspace)
    {
        workspace.MapGet("/alerts",async (HttpContext h,CancellationToken _)=>{
            var c=(NpgsqlConnection)h.Items["connection"]!;
            var account=(WorkspacePrincipal)h.Items["workspace"]!;
            return Results.Ok(await Active(c,await SiteSettings.Policy(c),account));
        });
        workspace.MapPost("/alerts/{key}/acknowledgment",Change);
    }

    public static Task<List<Dictionary<string,object?>>> Active(NpgsqlConnection c,SitePolicy site,
        WorkspacePrincipal? account=null,string? key=null)=>Query(c,"""
        WITH allowed AS (
            SELECT s.* FROM station_server s WHERE s.retired_at IS NULL AND (@p3 OR EXISTS (
                SELECT 1 FROM station_workspace_server ws JOIN station_workspace w ON w.id=ws.workspace_id
                WHERE ws.server_id=s.id AND (
                    (@p4='owner' AND w.owner_id=@p5) OR
                    (@p4='member' AND ws.workspace_id=@p6 AND EXISTS (
                        SELECT 1 FROM station_workspace_member m
                        JOIN station_workspace_group g ON g.id=m.group_id AND g.workspace_id=m.workspace_id
                        JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=g.workspace_id
                        WHERE m.workspace_id=w.id AND m.email=@p7 AND gs.server_id=s.id
                            AND g.permissions&&ARRAY['audit','audit.read']
                    ))
                )
            )
        )), notices AS (
            SELECT 'node' AS category,'node_offline' AS code,s.id AS server_id,s.name AS subject,s.last_poll AS seen,
                1::bigint AS occurrences,s.id::text AS source,s.last_poll::text AS version
            FROM allowed s WHERE s.last_poll<now()-make_interval(secs=>@p0)
            UNION ALL
            SELECT 'node','game_stale',s.id,s.name,coalesce(l.seen,s.acknowledged_at,s.last_poll),1::bigint,s.id::text,
                concat_ws(':',s.credential_revision::text,CASE WHEN s.game_kind='classified' THEN l.seen::text ELSE s.acknowledged_at::text END)
            FROM allowed s LEFT JOIN station_live l ON l.server_id=s.id
            WHERE s.last_poll>=now()-make_interval(secs=>@p0) AND
                (CASE WHEN s.game_kind='classified' THEN l.seen>=now()-interval '20 seconds'
                    ELSE s.acknowledged_at>=now()-make_interval(secs=>@p0) END) IS NOT TRUE
                AND (s.process_owner='managed' AND s.desired_process='stopped' AND s.process_status='stopped'
                    AND s.process_reported_at>=now()-make_interval(secs=>@p0)) IS NOT TRUE
            UNION ALL
            SELECT 'node',s.process_status,s.id,s.name,s.process_reported_at,1::bigint,s.id::text,
                coalesce((SELECT a.seq::text FROM station_audit a WHERE a.server_id=s.id AND a.operation='process.observed'
                          ORDER BY a.seq DESC LIMIT 1),s.process_revision::text)
            FROM allowed s WHERE s.process_status IN ('restart_limit','supervisor_error','stop_requires_operator','untracked_process')
            UNION ALL
            SELECT 'release',r.status,s.id,s.name,r.reported_at,1::bigint,s.id::text,r.revision::text
            FROM station_rollout r JOIN allowed s ON s.id=r.server_id
            WHERE r.status IN ('error','invalid_signature','auto_rolled_back','no_backup')
            UNION ALL
            SELECT 'security','login_failures',NULL::uuid,host(ip),max(at),count(*),host(ip),max(seq)::text
            FROM station_audit WHERE @p3 AND operation='account.login.failed' AND at>now()-interval '15 minutes' AND ip IS NOT NULL
            GROUP BY ip HAVING count(*)>=@p1
            UNION ALL
            SELECT 'security','ban_activity',NULL::uuid,coalesce(a.name,b.actor),b.seen,b.occurrences,b.actor,b.latest::text FROM (
                SELECT actor,max(at) AS seen,count(*) AS occurrences,max(seq) AS latest FROM station_audit
                WHERE @p3 AND operation IN ('ban.create','ban.group.create','proposal.approve') AND at>now()-interval '15 minutes'
                GROUP BY actor HAVING count(*)>=@p2
            ) b LEFT JOIN station_account a ON a.id::text=b.actor
            UNION ALL
            SELECT 'security','access_denied',b.server_id,coalesce(a.name,b.actor),max(b.at),count(*),
                concat_ws(':',b.server_id::text,b.workspace_id::text,b.actor),max(b.seq)::text
            FROM station_audit b LEFT JOIN station_account a ON a.id::text=b.actor
            WHERE b.operation='access.denied' AND b.at>now()-interval '15 minutes'
              AND (@p3 OR b.server_id IN (SELECT id FROM allowed) OR
                  (@p4='owner' AND b.workspace_id IN (SELECT id FROM station_workspace WHERE owner_id=@p5)))
            GROUP BY b.server_id,b.workspace_id,b.actor,a.name HAVING count(*)>=5
            UNION ALL
            SELECT 'security','audit_integrity',NULL::uuid,target,max(at),count(*),target,max(seq)::text
            FROM station_audit WHERE @p3 AND operation='audit.integrity.failed' AND at>now()-interval '7 days'
            GROUP BY target
        ), keyed AS (
            SELECT *,encode(sha256(convert_to(jsonb_build_array(category,code,source)::text,'UTF8')),'hex') AS alert_key FROM notices
        )
        SELECT k.category,k.code,k.server_id,k.subject,k.seen,k.occurrences,k.alert_key,
            encode(sha256(convert_to(k.version,'UTF8')),'hex') AS occurrence,
            ack.acknowledged_at,a.name AS acknowledged_by
        FROM keyed k LEFT JOIN station_alert_acknowledgment ack
            ON ack.alert_key=k.alert_key AND ack.occurrence=encode(sha256(convert_to(k.version,'UTF8')),'hex')
        LEFT JOIN station_account a ON a.id=ack.account_id
        WHERE (@p8::text IS NULL OR k.alert_key=@p8)
        ORDER BY (ack.acknowledged_at IS NOT NULL),k.seen DESC NULLS LAST,k.subject,k.code LIMIT 200
        """,site.NodeOfflineSeconds,site.AlertLoginFailures,site.AlertBanActions,account==null||account.Platform,
            account?.Role??"",account?.Id??Guid.Empty,account?.Scope??Guid.Empty,account?.Email??"",key);

    static async Task<IResult> Change(HttpContext h,string key,JsonElement body)
    {
        if(key.Length!=64||!key.All(Uri.IsHexDigit))throw new Problem(400,"告警标识无效");
        var occurrence=Input.Text(body,"occurrence",64);
        if(occurrence.Length!=64||!occurrence.All(Uri.IsHexDigit))throw new Problem(400,"告警版本无效");
        var action=Input.Text(body,"action",16);
        if(action is not("acknowledge" or "reopen"))throw new Problem(400,"无效的告警操作");
        var account=(WorkspacePrincipal)h.Items["workspace"]!;
        if(!account.Platform&&account.Role!="owner")throw new Problem(403,"只有服主或中心管理员可以处理告警");
        var c=(NpgsqlConnection)h.Items["connection"]!;
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        var valid=(await Query(c,"""
            SELECT 1 FROM station_account a JOIN station_workspace_login l ON l.id=a.id WHERE a.id=@p0 AND a.disabled_at IS NULL
                AND ((@p1 AND EXISTS(SELECT 1 FROM station_platform_admin p WHERE p.account_id=a.id))
                 OR (@p2='owner' AND l.owner_enabled))
            """,account.Id,account.Platform,account.Role)).Count>0;
        if(!valid)throw new Problem(403,"告警管理权限已失效");
        var row=(await Active(c,await SiteSettings.Policy(c),account,key)).SingleOrDefault();
        if(row==null||!Equals(row["occurrence"],occurrence))throw new Problem(409,"告警已变化，请刷新");
        var changed=action=="acknowledge"?
            await Query(c,"""
                INSERT INTO station_alert_acknowledgment(alert_key,occurrence,account_id) VALUES(@p0,@p1,@p2)
                ON CONFLICT(alert_key) DO UPDATE SET occurrence=excluded.occurrence,account_id=excluded.account_id,acknowledged_at=now()
                WHERE station_alert_acknowledgment.occurrence<>excluded.occurrence RETURNING acknowledged_at
                """,key,occurrence,account.Id):
            await Query(c,"DELETE FROM station_alert_acknowledgment WHERE alert_key=@p0 AND occurrence=@p1 RETURNING acknowledged_at",key,occurrence);
        if(changed.Count>0)
        {
            var details=new{code=row["code"],occurrence};
            var role=account.Platform?"platform-admin":"workspace-owner";
            if(row["server_id"] is Guid server)
                await Audit(c,server,account.Id.ToString(),role,"alert."+action,key,"",null,details,h.Connection.RemoteIpAddress?.ToString());
            else
                await Query(c,"""
                    INSERT INTO station_audit(actor,role,operation,target,reason,after_data,ip)
                    VALUES(@p0,@p1,@p2,@p3,'',@p4::jsonb,@p5::inet)
                    """,account.Id.ToString(),role,"alert."+action,key,JsonSerializer.Serialize(details),h.Connection.RemoteIpAddress?.ToString());
        }
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
