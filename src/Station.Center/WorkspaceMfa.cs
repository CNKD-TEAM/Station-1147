// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using static Store;

static class WorkspaceMfa
{
    const string Alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static void Map(RouteGroupBuilder workspace)
    {
        workspace.MapGet("/mfa",async (HttpContext h,IConfiguration config)=>{
            var row=await State(Connection(h),Account(h).Id,false);
            return Results.Ok(new{available=Key(config)!=null,enabled=row?["secret"]!=null});
        });
        workspace.MapPost("/mfa/start",Start).RequireRateLimiting("workspace-address");
        workspace.MapPost("/mfa/confirm",Confirm).RequireRateLimiting("workspace-address");
        workspace.MapPost("/mfa/disable",Disable).RequireRateLimiting("workspace-address");
    }

    static WorkspacePrincipal Account(HttpContext h)=>(WorkspacePrincipal)h.Items["workspace"]!;
    static NpgsqlConnection Connection(HttpContext h)=>(NpgsqlConnection)h.Items["connection"]!;

    static byte[]? Key(IConfiguration config){
        var buffer=new byte[32];
        return Convert.TryFromBase64String(config["Workspace:Mfa:EncryptionKey"]??"",buffer,out var length)&&length==32?buffer:null;
    }
    public static bool Configured(IConfiguration config)=>Key(config)!=null;

    static byte[] Encrypt(byte[] secret,byte[] key,Guid account)
    {
        var data=new byte[12+16+secret.Length];
        RandomNumberGenerator.Fill(data.AsSpan(0,12));
        using var cipher=new AesGcm(key,16);
        cipher.Encrypt(data.AsSpan(0,12),secret,data.AsSpan(28),data.AsSpan(12,16),account.ToByteArray());
        return data;
    }

    static byte[] Decrypt(byte[] data,IConfiguration config,Guid account)
    {
        var key=Key(config)??throw new Problem(503,"两步验证服务暂不可用，请联系站点管理员");
        var secret=new byte[data.Length-28];
        try{
            using var cipher=new AesGcm(key,16);
            cipher.Decrypt(data.AsSpan(0,12),data.AsSpan(28),data.AsSpan(12,16),secret,account.ToByteArray());
        }catch(CryptographicException){throw new Problem(503,"两步验证服务暂不可用，请联系站点管理员");}
        return secret;
    }

    static string Base32(ReadOnlySpan<byte> bytes)
    {
        var text=new StringBuilder();
        var buffer=0;
        var bits=0;
        foreach(var next in bytes){
            buffer=(buffer<<8)|next;
            bits+=8;
            while(bits>=5){bits-=5;text.Append(Alphabet[(buffer>>bits)&31]);}
        }
        if(bits>0)text.Append(Alphabet[(buffer<<(5-bits))&31]);
        return text.ToString();
    }

    static long? Step(byte[] secret,string provided,long previous)
    {
        if(provided.Length!=6||!provided.All(char.IsAsciiDigit))return null;
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds()/30;
        Span<byte> counter=stackalloc byte[8];
        for(long step=now-1;step<=now+1;step++){
            if(step<=previous)continue;
            BinaryPrimitives.WriteInt64BigEndian(counter,step);
            var hash=HMACSHA1.HashData(secret,counter);
            var value=(BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1]&15,4))&int.MaxValue)%1_000_000;
            if(CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(value.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)),
                Encoding.ASCII.GetBytes(provided)))return step;
        }
        return null;
    }

    static async Task<Dictionary<string,object?>?> State(NpgsqlConnection c,Guid account,bool locked)=>
        (await Query(c,"""
            SELECT secret,pending,last_step,pending_expires>now() AS valid,
                CASE WHEN failure_since>now()-interval '10 minutes' THEN failures ELSE 0 END AS recent_failures
            FROM station_workspace_mfa WHERE account_id=@p0
            """+
            (locked?" FOR UPDATE":""),account)).SingleOrDefault();

    internal static async Task CheckPassword(NpgsqlConnection c,Guid account,string password){
        var row=(await Query(c,"""
            SELECT l.salt,l.password_hash FROM station_workspace_login l JOIN station_account a ON a.id=l.id
            WHERE l.id=@p0 AND a.disabled_at IS NULL FOR SHARE OF l,a
            """,account)).SingleOrDefault();
        if(row==null||!CryptographicOperations.FixedTimeEquals(WorkspaceAuth.PasswordHash(password,(byte[])row["salt"]!),(byte[])row["password_hash"]!))
            throw new Problem(403,"当前密码不正确");
    }

    static async Task<IResult> Start(HttpContext h,IConfiguration config,JsonElement body)
    {
        var key=Key(config)??throw new Problem(503,"中心尚未配置两步验证");
        var actor=Account(h);
        var c=Connection(h);
        await using var tx=await c.BeginTransactionAsync();
        await CheckPassword(c,actor.Id,Input.Text(body,"password",128));
        var secret=RandomNumberGenerator.GetBytes(20);
        var rows=await Query(c,"""
            INSERT INTO station_workspace_mfa(account_id,pending,pending_expires) VALUES(@p0,@p1,now()+interval '10 minutes')
            ON CONFLICT(account_id) DO UPDATE SET pending=excluded.pending,pending_expires=excluded.pending_expires
            WHERE station_workspace_mfa.secret IS NULL RETURNING account_id
            """,actor.Id,Encrypt(secret,key,actor.Id));
        if(rows.Count==0)throw new Problem(409,"该账号已启用两步验证");
        await tx.CommitAsync();
        return Results.Ok(new{key=Base32(secret),account=actor.Email});
    }

    static async Task<IResult> Confirm(HttpContext h,IConfiguration config,JsonElement body)
    {
        var actor=Account(h);
        var c=Connection(h);
        var otp=Input.Text(body,"otp",12).Trim();
        await using var tx=await c.BeginTransactionAsync();
        var row=await State(c,actor.Id,true);
        if(row?["valid"] is not true||row["pending"] is not byte[] pending||row["secret"]!=null)
            throw new Problem(409,"设置已过期，请重新开始");
        var step=Step(Decrypt(pending,config,actor.Id),otp,-1)??throw new Problem(400,"动态码无效");
        await Query(c,"""
            UPDATE station_workspace_mfa SET secret=pending,pending=NULL,pending_expires=NULL,last_step=@p1 WHERE account_id=@p0
            """,actor.Id,step);
        var codes=Enumerable.Range(0,8).Select(_=>Convert.ToHexString(RandomNumberGenerator.GetBytes(10))).ToArray();
        await Query(c,"INSERT INTO station_workspace_mfa_code SELECT @p0,unnest(@p1::text[])",actor.Id,codes.Select(Digest).ToArray());
        await AuditChange(c,h,actor,true);
        await tx.CommitAsync();
        return Results.Ok(new{backupCodes=codes});
    }

    static async Task<IResult> Disable(HttpContext h,IConfiguration config,JsonElement body){
        var actor=Account(h);
        var c=Connection(h);
        await using var tx=await c.BeginTransactionAsync();
        await Query(c,"SELECT pg_advisory_xact_lock(11471001)");
        await CheckPassword(c,actor.Id,Input.Text(body,"password",128));
        if((await SiteSettings.Policy(c)).PlatformMfa&& (await Query(c,"""
            SELECT account_id FROM station_platform_admin WHERE account_id=@p0
            UNION SELECT account_id FROM station_reviewer WHERE account_id=@p0
            """,actor.Id)).Count>0)throw new Problem(403,"站点要求中心管理员及审核员启用两步验证");
        if(await Verify(c,config,actor.Id,Input.Text(body,"otp",40))!="valid"){
            await tx.CommitAsync();
            throw new Problem(400,"动态码或备用码无效，或尝试次数过多");
        }
        await Query(c,"DELETE FROM station_workspace_mfa WHERE account_id=@p0",actor.Id);
        await AuditChange(c,h,actor,false);
        await tx.CommitAsync();
        return Results.NoContent();
    }

    public static async Task<string> Verify(NpgsqlConnection c,IConfiguration config,Guid account,string input)
    {
        var row=await State(c,account,true);
        if(row?["secret"] is not byte[] secret)return "off";
        var provided=input.Trim().ToUpperInvariant();
        if(provided.Length==0)return "missing";
        var recent=(int)row["recent_failures"]!;
        if(recent>=10)return "invalid";
        long? step=null;
        bool valid;
        if(provided.Length==20&&provided.All(Uri.IsHexDigit)){
            var matches=await Query(c,"DELETE FROM station_workspace_mfa_code WHERE account_id=@p0 AND code_hash=@p1 RETURNING account_id",
                account,Digest(provided));
            valid=matches.Count==1;
        }else{
            step=Step(Decrypt(secret,config,account),provided,(long)row["last_step"]!);
            valid=step.HasValue;
        }
        if(valid){
            await Query(c,"UPDATE station_workspace_mfa SET last_step=coalesce(@p1::bigint,last_step),failures=0,failure_since=NULL WHERE account_id=@p0",account,step);
        }else await Query(c,"""
            UPDATE station_workspace_mfa SET failures=@p1,failure_since=CASE WHEN @p1=1 THEN now() ELSE failure_since END
            WHERE account_id=@p0
            """,account,recent+1);
        return valid?"valid":"invalid";
    }

    static async Task AuditChange(NpgsqlConnection c,HttpContext h,WorkspacePrincipal actor,bool enabled){
        await Query(c,"DELETE FROM station_workspace_session WHERE account_id=@p0 AND token_hash<>@p1",actor.Id,WorkspaceAuth.CurrentSession(h));
        await Query(c,"""
            INSERT INTO station_audit(actor,role,operation,target,reason,after_data,ip)
            VALUES(@p0,@p1,@p2,@p0,'',jsonb_build_object('enabled',@p3::boolean),@p4::inet)
            """,actor.Id.ToString(),actor.Role,enabled?"account.mfa.enable":"account.mfa.disable",enabled,h.Connection.RemoteIpAddress?.ToString());
    }
}

