// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Collections.Concurrent;
using System.Text.Json;
using Npgsql;
using static Store;

// Only the public challenge goes to the browser. Credentials, verifier and session stay in the app.
static class NativeSessions
{
    internal const int Hours = 30 * 24;
    static readonly ConcurrentDictionary<string,DateTime> proofs = new();

    internal static void Map(RouteGroupBuilder auth)
    {
        auth.MapPost("/native/proof", async (WorkspaceCaptcha cap, JsonElement b, HttpContext h) => {
            var challenge = Hex(b,"challenge");
            await cap.Verify(true,b,h.RequestAborted);
            foreach (var item in proofs)
                if (item.Value <= DateTime.UtcNow) proofs.TryRemove(item);
            if (proofs.Count >= 4096) throw new Problem(503,"验证服务繁忙，请稍后再试");
            proofs[challenge] = DateTime.UtcNow.AddMinutes(3);
            return Results.NoContent();
        }).RequireRateLimiting("workspace-address");
        auth.MapPost("/native/status", (JsonElement b) =>
            Results.Ok(new { ready=proofs.TryGetValue(Digest(Hex(b,"verifier")),out var expiry) && expiry>DateTime.UtcNow }));
    }

    static string Hex(JsonElement body,string name)
    {
        var s=Input.Text(body,name,64);
        if(s.Length!=64 || !s.All(Uri.IsHexDigit)) throw new Problem(400,"验证请求无效");
        return s;
    }

    internal static void Consume(JsonElement body)
    {
        if (!proofs.TryRemove(Digest(Hex(body,"verifier")),out var expiry) || expiry<=DateTime.UtcNow)
            throw new Problem(400,"请重新完成人机验证");
    }

    internal static async Task<IResult> Renew(HttpContext h)
    {
        var c=(NpgsqlConnection)h.Items["connection"]!;
        var rows=await Query(c,"""
            UPDATE station_workspace_session SET expires=now()+interval '720 hours'
            WHERE token_hash=@p0 AND native_remember AND expires>now()
            RETURNING expires
            """,WorkspaceAuth.CurrentSession(h));
        if(rows.Count==0) return Results.Unauthorized();
        WorkspaceAuth.RefreshCookie(h);
        return Results.Ok(new {expires=rows[0]["expires"]});
    }
}

