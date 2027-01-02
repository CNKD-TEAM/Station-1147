// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;
using static Store;

sealed record WorkspacePrincipal(Guid Id, Guid Scope, string Email, string Name, string Role, bool Platform, bool Reviewer);

static class WorkspaceAuth
{
    const string Cookie = "__Host-station1147";
    const string Client = "X-Station-Workspace";
    static readonly byte[] DummySalt = RandomNumberGenerator.GetBytes(16);
    static readonly byte[] DummyHash = RandomNumberGenerator.GetBytes(32);

    public static bool IsClient(HttpContext context) => context.Request.Headers[Client] == "1";

    public static void Configure(IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("chat-address", h => RateLimitPartition.GetFixedWindowLimiter(
                "chat:" + h.Connection.RemoteIpAddress,
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy("workspace-address", h => RateLimitPartition.GetFixedWindowLimiter(
                h.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
    }

    public static void Map(WebApplication app)
    {
        var auth = app.MapGroup("/workspace");
        auth.AddEndpointFilter(async (call, next) =>
        {
            var h = call.HttpContext;
            h.Response.Headers.CacheControl = "no-store";
            if (!IsClient(h)) return Results.StatusCode(403);
            try { return await next(call); }
            catch (Problem p) { return Results.Json(new { error=p.Message }, statusCode:p.Status); }
        });
        auth.MapPost("/send-code", SendCode).RequireRateLimiting("workspace-address");
        auth.MapPost("/signup", SignUp).RequireRateLimiting("workspace-address");
        auth.MapPost("/login", Login).RequireRateLimiting("workspace-address");
        // Bundled clients use the same in-page challenge and MFA as the web console.
        auth.MapPost("/client-login", (NpgsqlDataSource db,WorkspaceCaptcha cap,IConfiguration cfg,HttpContext h,JsonElement b) =>
            LoginCore(db,cap,cfg,h,b,false,packaged:true)).RequireRateLimiting("workspace-address");
        NativeSessions.Map(auth);
        auth.MapPost("/native/login", (NpgsqlDataSource db, WorkspaceCaptcha cap, IConfiguration cfg,HttpContext h,JsonElement b) =>
            LoginCore(db,cap,cfg,h,b,true)).RequireRateLimiting("workspace-address");
        WorkspaceRecovery.Map(auth);
        auth.MapGet("/site-profile", SiteSettings.Public);
        auth.MapPost("/logout", async (HttpContext h,NpgsqlDataSource db) =>
        {
            if (h.Request.Cookies[Cookie] is { Length:64 } token)
            {
                await using var c=await db.OpenConnectionAsync();
                await Query(c,"DELETE FROM station_workspace_session WHERE token_hash=@p0",Digest(token));
            }
            h.Response.Cookies.Delete(Cookie,Options());
            return Results.NoContent();
        });
    }

    static async Task<IResult> SendCode(NpgsqlDataSource db,IConfiguration cfg,IHostEnvironment env,WorkspaceCaptcha captcha,HttpContext h,JsonElement b)
    {
        await using var c=await db.OpenConnectionAsync();
        var email=Email(Input.Text(b,"email",254));
        var role=Role(b);
        var site=await SiteSettings.Policy(c);
        CheckRegistration(site,role);
        await captcha.Verify(site.CapSendCode,b,h.RequestAborted,"sendCode");
        await AllowedToRegister(c,role,email,Entry(b));
        var id=Guid.NewGuid();
        var code=Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
        WorkspaceMail.RequireConfiguration(cfg);
        var written=await Query(c,"""
            INSERT INTO station_workspace_verification(id,scope,email,code_hash,expires)
            VALUES(@p0,@p1,@p2,@p3,now()+make_interval(mins=>@p4))
            ON CONFLICT(scope,email) DO UPDATE SET id=excluded.id,code_hash=excluded.code_hash,
                expires=excluded.expires,attempts=0,sent_at=now()
            WHERE station_workspace_verification.sent_at <= now()-make_interval(secs=>@p5) RETURNING id
            """,id,Guid.Empty,email,Digest(code),site.CodeMinutes,site.CodeCooldownSeconds);
        if (written.Count==0) throw new Problem(429,$"请等待 {site.CodeCooldownSeconds} 秒后再请求验证码");
        try
        {
            await WorkspaceMail.SendVerification(cfg,env,email,code,site.SiteName,site.CodeMinutes,h.RequestAborted);
        }
        catch (Exception error) when (WorkspaceMail.IsTransportFailure(error))
        {
            await Query(c,"DELETE FROM station_workspace_verification WHERE id=@p0",id);
            h.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Workspace.Smtp")
                .LogWarning("Unable to deliver workspace verification mail ({ErrorType})",error.GetType().Name);
            throw new Problem(503,"暂时无法发送验证邮件");
        }
        return Results.Accepted(value:new { challenge=id,expiresMinutes=site.CodeMinutes });
    }

    static async Task<IResult> SignUp(NpgsqlDataSource db,WorkspaceCaptcha captcha,HttpContext h,JsonElement b)
    {
        var challenge=Input.Id(b,"challenge");
        var code=Input.Text(b,"code",12).Trim().ToUpperInvariant();
        var password=Input.Text(b,"password",128);
        var name=Input.Text(b,"name",64).Trim();
        await using var c=await db.OpenConnectionAsync();
        var email=Email(Input.Text(b,"email",254));
        var role=Role(b);
        var entry=Entry(b);
        var site=await SiteSettings.Policy(c);
        CheckRegistration(site,role);
        if (password.Length<site.PasswordMinimum) throw new Problem(400,$"密码至少需要 {site.PasswordMinimum} 个字符");
        await captcha.Verify(site.CapSignup,b,h.RequestAborted,"signup");
        var result=await Query(c,"""
            UPDATE station_workspace_verification SET attempts=attempts+1
            WHERE id=@p0 AND scope=@p1 AND email=@p2 AND expires>now() AND attempts<@p3
            RETURNING code_hash
            """,challenge,Guid.Empty,email,site.CodeAttempts);
        if (result.Count==0 || !FixedHash((string)result[0]["code_hash"]!,Digest(code)))
            throw new Problem(400,"邮箱验证码无效或已过期");

        var salt=RandomNumberGenerator.GetBytes(16);
        var hash=PasswordHash(password,salt);
        await using var tx=await c.BeginTransactionAsync();
        if ((await Query(c,"DELETE FROM station_workspace_verification WHERE id=@p0 AND expires>now() RETURNING id",challenge)).Count==0)
            throw new Problem(409,"邮箱验证码已使用");
        await AllowedToRegister(c,role,email,entry);
        var context=role=="member"?await MemberContext(c,email,entry):null;
        var account=Guid.NewGuid();
        // Legacy callers never receive this account's compatibility token.
        await Query(c,"INSERT INTO station_account(id,name,token_hash) VALUES(@p0,@p1,@p2)",account,name,Digest(NewToken()));
        var saved=await Query(c,"""
            INSERT INTO station_workspace_login(id,scope,email,salt,password_hash,owner_enabled)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5) ON CONFLICT(scope,email) DO NOTHING RETURNING id
            """,account,Guid.Empty,email,salt,hash,role=="owner");
        if (saved.Count==0) throw new Problem(409,"邮箱已登记，请登录");
        await CreateSession(h,c,account,role,context,site.SessionHours,b.TryGetProperty("remember",out var remember)&&remember.ValueKind==JsonValueKind.True);
        await tx.CommitAsync();
        return Results.Ok(new { registered=true });
    }

    static Task<IResult> Login(NpgsqlDataSource db,WorkspaceCaptcha captcha,IConfiguration config,HttpContext h,JsonElement b)
        => LoginCore(db,captcha,config,h,b,false);

    static async Task<IResult> LoginCore(NpgsqlDataSource db,WorkspaceCaptcha captcha,IConfiguration config,HttpContext h,JsonElement b,bool native,bool packaged=false)
    {
        var email=Email(Input.Text(b,"email",254));
        var password=Input.Text(b,"password",128);
        await using var c=await db.OpenConnectionAsync();
        var role=Role(b);
        var site=await SiteSettings.Policy(c);
        if (site.Maintenance&&role!="platform")throw new Problem(503,site.MaintenanceMessage);
        if(native && captcha.LoginRequired(site))NativeSessions.Consume(b);
        else await captcha.Verify(site.CapLogin,b,h.RequestAborted);
        var rows=await Query(c,"""
            SELECT l.id,l.salt,l.password_hash,l.owner_enabled,a.disabled_at FROM station_workspace_login l
            JOIN station_account a ON a.id=l.id WHERE l.scope=@p0 AND l.email=@p1
            """,Guid.Empty,email);
        var row=rows.SingleOrDefault();
        var candidate=PasswordHash(password,row?["salt"] as byte[] ?? DummySalt);
        if (!CryptographicOperations.FixedTimeEquals(candidate,row?["password_hash"] as byte[] ?? DummyHash) || row==null){
            await AuthAudit(c,h,null,"account.login.failed",role);
            throw new Problem(401,"邮箱或密码不匹配");
        }
        var account=(Guid)row["id"]!;
        if(row["disabled_at"]!=null)throw new Problem(403,"该账号已停用，请联系中心管理员");
        await using var tx=await c.BeginTransactionAsync();
        var authorized=(await Query(c,"""
            SELECT l.owner_enabled, (EXISTS(SELECT 1 FROM station_platform_admin WHERE account_id=l.id) OR
                EXISTS(SELECT 1 FROM station_reviewer WHERE account_id=l.id) OR
                EXISTS(SELECT 1 FROM station_ops_effective WHERE account_id=l.id)) AS platform
            FROM station_workspace_login l JOIN station_account a ON a.id=l.id
            WHERE l.id=@p0 AND l.password_hash=@p1 AND a.disabled_at IS NULL FOR SHARE OF l,a
            """,account,candidate)).SingleOrDefault();
        if(authorized==null)throw new Problem(401,"账号凭据已变更，请重新登录");
        var spaces=role=="member"?await MemberSpaces(c,email):null;
        if(role=="owner"&&authorized["owner_enabled"] is not true||role=="platform"&&authorized["platform"] is not true||
            role=="member"&&spaces?.Count==0)
        {
            var roles=new List<string>();
            if(authorized["owner_enabled"] is true)roles.Add("owner");
            if(authorized["platform"] is true)roles.Add("platform");
            if((spaces??await MemberSpaces(c,email)).Count>0)roles.Add("member");
            return Results.Json(new{error=roles.Count==0?"这个账号尚未获准进入管理平台":"账号和密码正确，请选择有权限的登录身份",roles},statusCode:403);
        }
        var context=spaces==null?null:MemberContext(spaces,Entry(b));
        var secondFactor=await WorkspaceMfa.Verify(c,config,account,Input.Text(b,"otp",40,false));
        if(secondFactor=="off"&&site.PlatformMfa&&role=="platform")
            throw new Problem(403,"中心管理入口需要两步验证。请先通过其他已授权身份在账号安全中启用");
        if(secondFactor=="missing")return Results.Json(new{error="请输入身份验证器动态码或备用码",mfaRequired=true},statusCode:401);
        if(secondFactor=="invalid"){
            await AuthAudit(c,h,account,"account.login.failed",role);
            await tx.CommitAsync();
            return Results.Json(new{error="动态码无效、已使用或尝试次数过多",mfaRequired=true},statusCode:401);
        }
        bool persist=b.TryGetProperty("remember",out var remember)&&remember.ValueKind==JsonValueKind.True;
        await CreateSession(h,c,account,role,context,site.SessionHours,persist,(native||packaged)&&persist);
        await AuthAudit(c,h,account,"account.login.success",role);
        await tx.CommitAsync();
        return Results.Ok(new { signedIn=true });
    }

    public static async Task<WorkspacePrincipal?> ResolveSession(NpgsqlConnection c,HttpContext h)
    {
        if (h.Request.Cookies[Cookie] is not { Length:64 } token) return null;
        var row=(await Query(c,"""
            SELECT l.id,s.context_id,s.role,l.email,a.name,
                EXISTS(SELECT 1 FROM station_platform_admin WHERE account_id=l.id) AS platform,
                EXISTS(SELECT 1 FROM station_reviewer WHERE account_id=l.id) AS reviewer,
                EXISTS(SELECT 1 FROM station_ops_effective WHERE account_id=l.id) AS operator
            FROM station_workspace_session s JOIN station_workspace_login l ON l.id=s.account_id
            JOIN station_account a ON a.id=l.id
            WHERE s.token_hash=@p0 AND s.expires>now() AND l.scope=@p1 AND a.disabled_at IS NULL AND (s.role<>'owner' OR l.owner_enabled) AND
                (s.role<>'member' OR EXISTS(SELECT 1 FROM station_workspace_member m
                    WHERE m.email=l.email AND (s.context_id IS NULL OR m.workspace_id=s.context_id)))
            """,Digest(token),Guid.Empty)).SingleOrDefault();
        if(row==null)return null;
        var role=(string)row["role"]!;
        var platform=role=="platform";
        if(platform&&row["platform"] is not true&&row["reviewer"] is not true&&row["operator"] is not true)return null;
        return new((Guid)row["id"]!,row["context_id"] as Guid? ?? Guid.Empty,(string)row["email"]!,(string)row["name"]!,role,
            platform&&row["platform"] is true,platform&&row["reviewer"] is true);
    }

    public static bool AllowsLegacyPath(HttpContext h,WorkspacePrincipal principal)
    {
        if (h.Request.Path.StartsWithSegments("/api/servers",out var remainder))
            return remainder.HasValue&&(principal.Role=="owner"||principal.Role=="member"&&principal.Scope!=Guid.Empty);
        return (principal.Platform && (h.Request.Path.StartsWithSegments("/api/platform")||h.Request.Path=="/api/reviews/settings")) ||
            (principal.Reviewer && (h.Request.Path.StartsWithSegments("/api/reviews") ||
            h.Request.Path.StartsWithSegments("/api/appeals") || h.Request.Path.StartsWithSegments("/api/announcements/site")));
    }

    static async Task CreateSession(HttpContext h,NpgsqlConnection c,Guid account,string role,Guid? context,int hours,bool remember=false,bool native=false)
    {
        if(native)hours=NativeSessions.Hours;
        if (h.Request.Cookies[Cookie] is { Length:64 } previous)
            await Query(c,"DELETE FROM station_workspace_session WHERE token_hash=@p0",Digest(previous));
        var token=NewToken();
        var agent=new string(h.Request.Headers.UserAgent.ToString().Where(ch=>!char.IsControl(ch)).Take(180).ToArray());
        await Query(c,"""
            INSERT INTO station_workspace_session(token_hash,account_id,expires,role,context_id,created_at,client_label,native_remember)
            VALUES(@p0,@p1,now()+make_interval(hours=>@p4),@p2,@p3,now(),@p5,@p6)
            """,Digest(token),account,role,context,hours,agent,native);
        var options=Options();
        if(remember)options.MaxAge=TimeSpan.FromHours(hours);
        h.Response.Cookies.Append(Cookie,token,options);
    }

    internal static void RefreshCookie(HttpContext h)
    {
        var options=Options();
        options.MaxAge=TimeSpan.FromHours(NativeSessions.Hours);
        h.Response.Cookies.Append(Cookie,h.Request.Cookies[Cookie]!,options);
    }
    static CookieOptions Options() => new() { Secure=true,HttpOnly=true,SameSite=SameSiteMode.Strict,Path="/" };
    internal static string CurrentSession(HttpContext h)=>Digest(h.Request.Cookies[Cookie]??"");
    static Task AuthAudit(NpgsqlConnection c,HttpContext h,Guid? account,string operation,string role)=>Query(c,"""
        INSERT INTO station_audit(actor,role,operation,target,reason,ip)
        VALUES(@p0,@p1,@p2,@p3,'',@p4::inet)
        """,account?.ToString()??"anonymous",role,operation,account?.ToString(),h.Connection.RemoteIpAddress?.ToString());
    static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    static string Role(JsonElement b)
    {
        var role=Input.Text(b,"role",12,false);
        return role switch { ""=>"owner", "owner" or "member" or "platform"=>role, _=>throw new Problem(400,"登录入口无效") };
    }

    static string Entry(JsonElement body)=>Input.Text(body,"entry",24,false).Trim().ToUpperInvariant();

    public static Task<List<Dictionary<string,object?>>> MemberSpaces(NpgsqlConnection c,string email)=>
        Query(c,"""
            SELECT w.id,w.name,w.entry_code FROM station_workspace_member m
            JOIN station_workspace w ON w.id=m.workspace_id WHERE m.email=@p0 ORDER BY w.name,w.id
            """,email);

    static async Task<Guid?> MemberContext(NpgsqlConnection c,string email,string entry)=>
        MemberContext(await MemberSpaces(c,email),entry);

    static Guid? MemberContext(List<Dictionary<string,object?>> spaces,string entry)
    {
        if(spaces.Count==0)throw new Problem(403,"请由服主先把邮箱加入权限组");
        if(entry.Length==0)return spaces.Count==1?(Guid)spaces[0]["id"]!:null;
        var selected=spaces.SingleOrDefault(w=>Equals(w["entry_code"],entry))??throw new Problem(403,"邀请码无效或账号未获该服主授权");
        return (Guid)selected["id"]!;
    }

    public static async Task SelectMemberSpace(NpgsqlConnection c,HttpContext h,WorkspacePrincipal principal,Guid context)
    {
        if(principal.Role!="member"||(await MemberSpaces(c,principal.Email)).All(row=>!Equals(row["id"],context)))
            throw new Problem(403,"账号没有该服主的管理权限");
        await using var tx=await c.BeginTransactionAsync();
        var prior=(await Query(c,"SELECT native_remember FROM station_workspace_session WHERE token_hash=@p0 AND expires>now() FOR UPDATE",CurrentSession(h))).SingleOrDefault()??throw new Problem(401,"登录已失效");
        bool persistent=prior["native_remember"] is true;
        await CreateSession(h,c,principal.Id,principal.Role,context,(await SiteSettings.Policy(c)).SessionHours,persistent,persistent);
        await tx.CommitAsync();
    }

    static void CheckRegistration(SitePolicy site,string role)
    {
        if(role=="platform")throw new Problem(403,"中心平台管理员需要由运维人员授权");
        if(site.Maintenance)throw new Problem(503,site.MaintenanceMessage);
        if(role=="owner"&&!site.OwnerRegistration||role=="member"&&!site.MemberRegistration)
            throw new Problem(403,"该入口当前暂停注册");
    }

    static async Task AllowedToRegister(NpgsqlConnection c,string role,string email,string entry)
    {
        if(role=="platform")throw new Problem(403,"中心平台管理员需要由运维人员授权");
        if(role=="member")await MemberContext(c,email,entry);
        if ((await Query(c,"SELECT 1 FROM station_workspace_login WHERE scope=@p0 AND email=@p1",Guid.Empty,email)).Count>0)
            throw new Problem(409,"邮箱已登记，请登录");
    }

    public static string Email(string text)
    {
        var normalized=text.Trim().ToLowerInvariant();
        if (!MailAddress.TryCreate(normalized,out var address) || address.Address!=normalized || address.User.Length>64)
            throw new Problem(400,"邮箱地址无效");
        return normalized;
    }

    internal static byte[] PasswordHash(string password,byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password,salt,600_000,HashAlgorithmName.SHA256,32);

    static bool FixedHash(string a,string b) =>
        CryptographicOperations.FixedTimeEquals(Convert.FromHexString(a),Convert.FromHexString(b));
}
