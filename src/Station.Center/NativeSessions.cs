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
    sealed record Proof(string Purpose, DateTime Expiry);
    static readonly ConcurrentDictionary<string,Proof> proofs = new();

    internal static void Map(RouteGroupBuilder auth)
    {
        auth.MapPost("/native/proof", async (WorkspaceCaptcha cap, JsonElement b, HttpContext h) => {
            var challenge = Hex(b,"challenge");
            var purpose = Input.Text(b,"purpose",32,false);
            if (string.IsNullOrEmpty(purpose)) purpose = "login"; // Clients before D.6.5.1
            if (purpose is not ("login" or "sendCode" or "signup" or "recoverySend" or "recoveryReset"))
                throw new Problem(400,"不支持的验证用途");
            if (!cap.Configured) throw new Problem(503,"人机验证暂不可用");
            await cap.Verify(true,b,h.RequestAborted);
            foreach (var item in proofs)
                if (item.Value.Expiry <= DateTime.UtcNow) proofs.TryRemove(item);
            if (proofs.Count >= 4096) throw new Problem(503,"验证服务繁忙，请稍后再试");
            proofs[challenge] = new Proof(purpose,DateTime.UtcNow.AddMinutes(3));
            return Results.NoContent();
        }).RequireRateLimiting("workspace-address");
        auth.MapPost("/native/status", (JsonElement b, HttpContext h) => {
            h.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { ready=proofs.TryGetValue(Digest(Hex(b,"verifier")),out var proof) && proof.Expiry>DateTime.UtcNow });
        });
    }

    static string Hex(JsonElement body,string name)
    {
        var s=Input.Text(body,name,64);
        if(s.Length!=64 || !s.All(Uri.IsHexDigit)) throw new Problem(400,"验证请求无效");
        return s;
    }

    internal static void Consume(JsonElement body, string purpose="login")
    {
        if (!proofs.TryRemove(Digest(Hex(body,"verifier")),out var proof) || proof.Expiry<=DateTime.UtcNow || proof.Purpose!=purpose)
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

