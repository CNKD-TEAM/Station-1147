// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

// A bulk confirmation refers to one particular verified release and one live pilot.
// Re-read it during dispatch so a rollback, lost heartbeat or key rotation stops expansion.
static class BatchPilot
{
    internal sealed record Result(Guid? Plugin,Guid? Node);

    internal static async Task<Result> Current(NpgsqlConnection c)
    {
        var plugin=PluginPolicy.Latest;
        var node=NodeUpdates.Latest;
        if(plugin==null&&node==null)return new(null,null);
        var timeout=(await SiteSettings.Policy(c)).NodeOfflineSeconds;
        var r=(await Query(c,"""
            WITH managed AS (
                SELECT id,node_version,credential_revision FROM station_server
                WHERE game_kind='classified' AND process_owner='managed' AND retired_at IS NULL
                  AND NOT center_locked AND NOT maintenance AND NOT restart_pending
                  AND last_poll>=clock_timestamp()-make_interval(secs=>@p4)
            )
            SELECT (
                SELECT s.id FROM managed s JOIN station_plugin_requirement q ON q.server_id=s.id
                JOIN station_live l ON l.server_id=s.id
                LEFT JOIN station_rollout r ON r.server_id=s.id AND r.release_id=q.release_id
                WHERE q.target=@p0 AND q.requested_digest=@p1 AND q.verified IS NOT NULL
                  AND q.source IN ('single','owner') AND l.plugin_version=q.target
                  AND l.seen>=clock_timestamp()-interval '20 seconds' AND l.boot IS DISTINCT FROM q.initial_boot
                  AND (r.status IS NULL OR r.status IN ('installed','cancelled'))
                ORDER BY q.verified DESC,s.id LIMIT 1
            ) AS plugin, (
                SELECT s.id FROM managed s JOIN station_node_upgrade u ON s.id=u.server_id
                WHERE u.target=@p2 AND u.digest=@p3 AND u.status='verified'
                  AND s.node_version=u.target AND u.credential_revision=s.credential_revision
                ORDER BY u.requested DESC,s.id LIMIT 1
            ) AS node
            """,plugin?.Version??"",plugin?.Digest??"",node?.Version??"",node?.Digest??"",timeout)).Single();
        return new(r["plugin"] as Guid?,r["node"] as Guid?);
    }

    internal static async Task Check(NpgsqlConnection c,JsonElement body,bool node)
    {
        var current=await Current(c);
        if(!body.TryGetProperty("pilot",out var value)||value.ValueKind!=JsonValueKind.String||
           !value.TryGetGuid(out var id)||id!=(node?current.Node:current.Plugin))
            throw new Problem(409,"试用服尚未验版或状态已变化。请先单独更新一台守护服，确认新版在线后再扩批。");
    }
}
