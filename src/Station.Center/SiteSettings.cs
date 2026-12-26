// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using Npgsql;
using static Store;

sealed record SitePolicy
{
    public string SiteName {get;init;} = "站点 1147";
    public string SiteDescription {get;init;} = "管理游戏服、权限组和管理成员。";
    public string LoginAnnouncement {get;init;} = "";
    public string SupportEmail {get;init;} = "";
    public string RulesUrl {get;init;} = "";
    public string PrivacyUrl {get;init;} = "";
    public bool OwnerRegistration {get;init;} = true;
    public bool MemberRegistration {get;init;} = true;
    public int PasswordMinimum {get;init;} = 8;
    public int SessionHours {get;init;} = 8;
    public int CodeMinutes {get;init;} = 10;
    public int CodeCooldownSeconds {get;init;} = 60;
    public int CodeAttempts {get;init;} = 5;
    public bool CapLogin {get;init;} = true;
    public bool CapSendCode {get;init;} = true;
    public bool CapSignup {get;init;} = true;
    public bool Maintenance {get;init;} = false;
    public string MaintenanceMessage {get;init;} = "站点维护中，暂时暂停服主和管理成员的新登录与注册。";
    public int NodeOfflineSeconds {get;init;} = 30;
    public int AlertLoginFailures {get;init;} = 8;
    public int AlertBanActions {get;init;} = 10;
    public int EvidenceRetentionDays {get;init;}
    public bool PlatformMfa {get;init;} = false;
}

static class SiteSettings
{
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    sealed record Snapshot(long Revision,SitePolicy Policy);

    public static void Map(RouteGroupBuilder workspace)
    {
        workspace.MapGet("/site-settings",Read);
        workspace.MapPost("/site-settings",Save);
        workspace.MapPost("/site-settings/check-mail",async(HttpContext h,IConfiguration config,IHostEnvironment env)=>{
            RequirePlatform(h);
            try { await WorkspaceMail.Check(config,env); }
            catch(Exception error) when(error is Problem || WorkspaceMail.IsTransportFailure(error))
            {
                throw new Problem(503,"邮件服务连接或认证失败");
            }
            return Results.Ok(new{ready=true});
        });
    }

    public static async Task<IResult> Public(NpgsqlDataSource db,WorkspaceCaptcha captcha)
    {
        await using var c=await db.OpenConnectionAsync();
        var site=await Policy(c);
        return Results.Ok(new{
            site.SiteName,site.SiteDescription,site.LoginAnnouncement,site.SupportEmail,site.RulesUrl,site.PrivacyUrl,
            site.Maintenance,site.MaintenanceMessage,site.OwnerRegistration,site.MemberRegistration,site.PasswordMinimum,
            appealContacts=LiveManagement.PublicAppeal((string)(await Query(c,"SELECT appeal_group FROM station_governance_config WHERE singleton")).Single()["appeal_group"]!),
            captcha=captcha.PublicSettings(site)
        });
    }

    public static async Task<SitePolicy> Policy(NpgsqlConnection c)=>(await Load(c)).Policy;

    static async Task<Snapshot> Load(NpgsqlConnection c,bool lockRow=false)
    {
        var row=(await Query(c,"SELECT revision,settings FROM station_site_settings WHERE singleton"+(lockRow?" FOR UPDATE":""))).Single();
        return new((long)row["revision"]!,JsonSerializer.Deserialize<SitePolicy>((string)row["settings"]!,Json)!);
    }

    static WorkspacePrincipal RequirePlatform(HttpContext h)
    {
        if(h.Items["workspace"] is not WorkspacePrincipal {Platform:true} account)
            throw new Problem(403,"仅中心平台管理员可以修改站点设置");
        return account;
    }

    static async Task<IResult> Read(HttpContext h,IConfiguration config,WorkspaceCaptcha captcha)
    {
        RequirePlatform(h);
        var c=(NpgsqlConnection)h.Items["connection"]!;
        var snapshot=await Load(c);
        var governance=(await Query(c,"SELECT permanent,temporary,appeal_group FROM station_governance_config WHERE singleton")).Single();
        return Results.Ok(new{
            snapshot.Revision,snapshot.Policy,governance,
            integrations=new{
                captcha=captcha.Configured,capEndpoint=captcha.Endpoint,
                mail=!(string.IsNullOrWhiteSpace(config["Workspace:Smtp:Host"])||string.IsNullOrWhiteSpace(config["Workspace:Smtp:From"])),
                mailFrom=config["Workspace:Smtp:From"],
                publicOrigin=config["Workspace:PublicOrigin"],bundles=Directory.Exists(config["Workspace:DeploymentDirectory"])
            }
        });
    }

    static async Task<IResult> Save(HttpContext h,JsonElement body,IConfiguration config)
    {
        var account=RequirePlatform(h);
        var c=(NpgsqlConnection)h.Items["connection"]!;
        var reason=Input.AuditNote(body);
        if(!body.TryGetProperty("revision",out var revision)||!revision.TryGetInt64(out var expected)||
            !body.TryGetProperty("policy",out var raw)||raw.ValueKind!=JsonValueKind.Object)
            throw new Problem(400,"请先加载站点设置");
        SitePolicy next;
        try{next=raw.Deserialize<SitePolicy>(Json)!;}
        catch(JsonException){throw new Problem(400,"站点设置字段格式无效");}
        next=Validate(next);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        if((await Query(c,"""
            SELECT 1 FROM station_platform_admin p JOIN station_account a ON a.id=p.account_id
            WHERE a.id=@p0 AND a.disabled_at IS NULL
            """,account.Id)).Count==0)throw new Problem(403,"中心管理员权限已失效");
        var prior=await Load(c,true);
        if(prior.Revision!=expected)throw new Problem(409,"站点设置已被其他管理员修改，请刷新后再保存");
        var requireMfa=next.PlatformMfa&&!prior.Policy.PlatformMfa;
        if(next.PlatformMfa&&!WorkspaceMfa.Configured(config))throw new Problem(409,"先由运维配置两步验证服务");
        if(requireMfa&&(await Query(c,"""
            SELECT a.id FROM station_account a JOIN station_workspace_login l ON l.id=a.id
            LEFT JOIN station_workspace_mfa m ON m.account_id=a.id
            WHERE a.disabled_at IS NULL AND m.secret IS NULL AND (
                EXISTS(SELECT 1 FROM station_platform_admin WHERE account_id=a.id) OR
                EXISTS(SELECT 1 FROM station_reviewer WHERE account_id=a.id)) LIMIT 1
            """)).Count>0)throw new Problem(409,"请先让所有启用的中心管理员和审核员注册两步验证");
        if(requireMfa)await Query(c,"DELETE FROM station_workspace_session WHERE role='platform'");
        var saved=(await Query(c,"UPDATE station_site_settings SET settings=@p0::jsonb,revision=revision+1 WHERE singleton RETURNING revision",
            JsonSerializer.Serialize(next,Json))).Single();
        await Query(c,"""
            INSERT INTO station_audit(actor,role,operation,target,reason,before_data,after_data,ip)
            VALUES(@p0,'platform-admin','site.settings.update','site',@p1,@p2::jsonb,@p3::jsonb,@p4::inet)
            """,account.Id.ToString(),reason,JsonSerializer.Serialize(prior.Policy,Json),JsonSerializer.Serialize(next,Json),
            h.Connection.RemoteIpAddress?.ToString());
        await tx.CommitAsync();
        return Results.Ok(new{revision=saved["revision"],reauthenticate=requireMfa});
    }

    static SitePolicy Validate(SitePolicy next)
    {
        if(next.EvidenceRetentionDays is <0 or >3650)
            throw new Problem(400,"证据保留天数须为 0 至 3650 的整数");
        if(next.PasswordMinimum is <8 or >64||next.SessionHours is <1 or >48||
            next.CodeMinutes is <3 or >30||next.CodeCooldownSeconds is <30 or >600||
            next.CodeAttempts is <3 or >10||next.NodeOfflineSeconds is <15 or >300||
            next.AlertLoginFailures is <3 or >100||next.AlertBanActions is <3 or >100)
            throw new Problem(400,"安全参数超出页面标明的范围");
        var email=Clean(next.SupportEmail,254);
        if(email.Length>0)email=WorkspaceAuth.Email(email);
        var name=Clean(next.SiteName,70,true);
        if(name.Any(char.IsControl))throw new Problem(400,"站点名称需要填写一行文字");
        return next with{
            SiteName=name,SiteDescription=Clean(next.SiteDescription,240),
            LoginAnnouncement=Clean(next.LoginAnnouncement,800),SupportEmail=email,
            RulesUrl=Link(next.RulesUrl),PrivacyUrl=Link(next.PrivacyUrl),
            MaintenanceMessage=Clean(next.MaintenanceMessage,500,next.Maintenance)
        };
    }

    static string Clean(string? value,int limit,bool required=false)
    {
        var text=value?.Trim()??"";
        if(text.Length>limit||required&&text.Length==0)throw new Problem(400,"站点资料为空或超长");
        return text;
    }

    static string Link(string? value)
    {
        var text=Clean(value,400);
        if(text.Length>0&&(!Uri.TryCreate(text,UriKind.Absolute,out var uri)||uri.Scheme!=Uri.UriSchemeHttps||
            uri.Host.Length==0||uri.UserInfo.Length>0))
            throw new Problem(400,"站点链接需要有效的 HTTPS 地址");
        return text;
    }
}
