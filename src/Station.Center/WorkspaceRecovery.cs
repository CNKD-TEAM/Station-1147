// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using static Store;

static class WorkspaceRecovery
{
    public static void Map(RouteGroupBuilder auth)
    {
        auth.MapPost("/recovery/send",Send).RequireRateLimiting("workspace-address");
        auth.MapPost("/recovery/reset",Reset).RequireRateLimiting("workspace-address");
    }

    static async Task<IResult> Send(NpgsqlDataSource db,IConfiguration config,IHostEnvironment environment,
        WorkspaceCaptcha captcha,HttpContext h,JsonElement body)
    {
        var email=WorkspaceAuth.Email(Input.Text(body,"email",254));
        await using var c=await db.OpenConnectionAsync();
        var site=await SiteSettings.Policy(c);
        await captcha.Verify(site.CapLogin,body,h.RequestAborted,"recoverySend");
        WorkspaceMail.RequireConfiguration(config);
        var account=await Find(c,email);
        if(account.HasValue)
        {
            var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
            var hash=Digest(token);
            var accepted=await Query(c,"""
                INSERT INTO station_workspace_recovery(account_id,kind,token_hash,expires)
                VALUES(@p0,'email',@p1,now()+make_interval(mins=>@p2))
                ON CONFLICT(account_id,kind) DO UPDATE SET token_hash=excluded.token_hash,expires=excluded.expires,
                    sent_at=excluded.sent_at,attempts=0
                WHERE station_workspace_recovery.sent_at<=now()-make_interval(secs=>@p3)
                RETURNING account_id
                """,account.Value,hash,site.CodeMinutes,site.CodeCooldownSeconds);
            if(accepted.Count>0)
            {
                try{await WorkspaceMail.SendRecovery(config,environment,email,token,site.SiteName,site.CodeMinutes,h.RequestAborted);}
                catch(Exception error) when(WorkspaceMail.IsTransportFailure(error))
                {
                    await Query(c,"DELETE FROM station_workspace_recovery WHERE account_id=@p0 AND kind='email' AND token_hash=@p1",account.Value,hash);
                    h.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Workspace.Recovery")
                        .LogWarning("Unable to deliver recovery email ({ErrorType})",error.GetType().Name);
                }
            }
        }
        return Results.Accepted(value:new{expiresMinutes=site.CodeMinutes});
    }

    static async Task<IResult> Reset(NpgsqlDataSource db,WorkspaceCaptcha captcha,HttpContext h,JsonElement body)
    {
        var email=WorkspaceAuth.Email(Input.Text(body,"email",254));
        var token=Input.Text(body,"token",64).Trim().ToUpperInvariant();
        var password=Input.Text(body,"password",128);
        await using var c=await db.OpenConnectionAsync();
        var site=await SiteSettings.Policy(c);
        if(password.Length<site.PasswordMinimum)throw new Problem(400,$"密码至少需要 {site.PasswordMinimum} 个字符");
        await captcha.Verify(site.CapLogin,body,h.RequestAborted,"recoveryReset");
        var kind=token.Length==64?"operator":"email";
        if(token.Length is not (12 or 64)||!token.All(Uri.IsHexDigit))throw InvalidCode();
        var account=await Find(c,email);
        if(account==null)throw InvalidCode();
        var hash=Digest(token);
        var candidate=(await Query(c,"""
            UPDATE station_workspace_recovery SET attempts=attempts+1
            WHERE account_id=@p0 AND kind=@p1 AND attempts<@p2 AND expires>now() RETURNING token_hash
            """,account.Value,kind,site.CodeAttempts)).SingleOrDefault();
        if(candidate?["token_hash"] is not string expected||!CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(expected),Convert.FromHexString(hash)))throw InvalidCode();

        var salt=RandomNumberGenerator.GetBytes(16);
        var passwordHash=WorkspaceAuth.PasswordHash(password,salt);
        await using var tx=await c.BeginTransactionAsync();
        var active=await Query(c,"""
            SELECT a.id FROM station_workspace_login l JOIN station_account a ON a.id=l.id
            WHERE a.id=@p0 AND a.disabled_at IS NULL FOR UPDATE OF l,a
            """,account.Value);
        if(active.Count==0)throw InvalidCode();
        var used=await Query(c,"""
            DELETE FROM station_workspace_recovery WHERE account_id=@p0 AND kind=@p1 AND token_hash=@p2 AND expires>now()
            RETURNING account_id
            """,account.Value,kind,hash);
        if(used.Count==0)throw InvalidCode();
        await Query(c,"DELETE FROM station_workspace_recovery WHERE account_id=@p0",account.Value);
        await Query(c,"UPDATE station_workspace_login SET salt=@p1,password_hash=@p2 WHERE id=@p0",account.Value,salt,passwordHash);
        await Query(c,"DELETE FROM station_workspace_session WHERE account_id=@p0",account.Value);
        await Query(c,"""
            INSERT INTO station_audit(actor,role,operation,target,reason,ip)
            VALUES(@p0,'workspace-account','account.password.reset',@p0,@p1,@p2::inet)
            """,account.Value.ToString(),kind=="email"?"邮箱验证重设密码":"一次性恢复凭据重设密码",h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{reset=true});
    }

    public static async Task<string> Issue(NpgsqlConnection c,string address)
    {
        var email=WorkspaceAuth.Email(address);
        await using var tx=await c.BeginTransactionAsync();
        var account=await Find(c,email)??throw new InvalidOperationException("该邮箱没有启用的管理账号");
        var token=await Issue(c,account,"local-provision","operator",null);
        await tx.CommitAsync();
        return token;
    }

    internal const int LinkLifetimeMinutes=120;

    internal static async Task<string> Issue(NpgsqlConnection c,Guid account,string actor,string role,string? ip)
    {
        var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await Query(c,"""
            INSERT INTO station_workspace_recovery(account_id,kind,token_hash,expires)
            VALUES(@p0,'operator',@p1,now()+make_interval(mins=>@p2))
            ON CONFLICT(account_id,kind) DO UPDATE SET token_hash=excluded.token_hash,expires=excluded.expires,
                attempts=0,sent_at=excluded.sent_at
            """,account,Digest(token),LinkLifetimeMinutes);
        await Query(c,"""
            INSERT INTO station_audit(actor,role,operation,target,reason,ip)
            VALUES(@p0,@p1,'account.recovery.issue',@p2,'签发一次性密码重置链接',@p3::inet)
            """,actor,role,account.ToString(),ip);
        return token;
    }

    static async Task<Guid?> Find(NpgsqlConnection c,string email)=>(await Query(c,"""
        SELECT l.id FROM station_workspace_login l JOIN station_account a ON a.id=l.id
        WHERE l.scope=@p0 AND l.email=@p1 AND a.disabled_at IS NULL
        """,Guid.Empty,email)).SingleOrDefault()?["id"] as Guid?;

    static Problem InvalidCode()=>new(400,"恢复凭据无效、已用过或已过期，请重新申请");
}
