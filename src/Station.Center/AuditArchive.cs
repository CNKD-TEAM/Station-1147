// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using static Store;

sealed class AuditArchive(NpgsqlDataSource db,ILogger<AuditArchive> log):BackgroundService
{
    record Seal(string Day,long Count,string Digest,string Signature);
    static string Required(string name)=>Environment.GetEnvironmentVariable(name) is {Length:>0} value
        ?value:throw new InvalidOperationException("未配置 "+name);
    static string Location(string day)=>Path.Combine(Path.GetFullPath(Required("STATION_AUDIT_DIR")),day);
    static ECDsa Key(bool signing)
    {
        var key=ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(Required(signing?"STATION_AUDIT_SIGN_KEY":"STATION_AUDIT_VERIFY_KEY")));
        return key;
    }
    static byte[] Message(string day,long count,string digest)=>
        Encoding.UTF8.GetBytes("station-audit-v1\n"+day+"\n"+count.ToString(CultureInfo.InvariantCulture)+"\n"+digest);
    static async Task<string> Hash(string path,CancellationToken token)
    {
        await using var file=File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file,token));
    }

    static async Task<long> WriteDay(NpgsqlConnection c,DateTime date,Stream output,CancellationToken token)
    {
        await using var cmd=new NpgsqlCommand("""
            SELECT row_to_json(a)::text FROM station_audit a
            WHERE at>=@day AND at<@end ORDER BY seq
            """,c);
        cmd.Parameters.AddWithValue("day",date);
        cmd.Parameters.AddWithValue("end",date.AddDays(1));
        cmd.CommandTimeout=300;
        await using var reader=await cmd.ExecuteReaderAsync(token);
        await using var writer=new StreamWriter(output,new UTF8Encoding(false),65536,true){NewLine="\n"};
        long count=0;
        while(await reader.ReadAsync(token)){
            await writer.WriteLineAsync(reader.GetString(0).AsMemory(),token);
            count++;
        }
        return count;
    }

    static async Task Export(NpgsqlConnection c,string day,DateTime date,CancellationToken token)
    {
        var folder=Location(day);
        if(Directory.Exists(folder))return;
        using var key=Key(true);
        using var verify=Key(false);
        if(!key.ExportSubjectPublicKeyInfo().SequenceEqual(verify.ExportSubjectPublicKeyInfo()))
            throw new InvalidDataException("审计签名密钥与校验公钥不匹配");
        var stage=folder+"-"+Guid.NewGuid().ToString("N")+".partial";
        Directory.CreateDirectory(stage);
        var file=Path.Combine(stage,"audit.jsonl");
        long count;
        await using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            count=await WriteDay(c,date,stream,token);
        var digest=await Hash(file,token);
        var sig=key.SignData(Message(day,count,digest),HashAlgorithmName.SHA256);
        var seal=new Seal(day,count,digest,Convert.ToBase64String(sig));
        await File.WriteAllTextAsync(Path.Combine(stage,"seal.json"),JsonSerializer.Serialize(seal),token);
        Directory.Move(stage,folder);
    }

    static async Task Verify(NpgsqlConnection c,string day,DateTime date,bool restore,CancellationToken token)
    {
        var file=Path.Combine(Location(day),"audit.jsonl");
        var seal=JsonSerializer.Deserialize<Seal>(await File.ReadAllTextAsync(Path.Combine(Location(day),"seal.json"),token))
            ??throw new InvalidDataException("缺少审计签名");
        using var key=Key(false);
        if(seal.Day!=day||!key.VerifyData(Message(day,seal.Count,seal.Digest),Convert.FromBase64String(seal.Signature),HashAlgorithmName.SHA256))
            throw new InvalidDataException("审计签名不匹配");
        if(!restore){
            if(await Hash(file,token)!=seal.Digest)throw new InvalidDataException("审计归档摘要不匹配");
            using var sha=SHA256.Create();
            using var sink=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write);
            long actual=await WriteDay(c,date,sink,token);
            sink.FlushFinalBlock();
            if(actual!=seal.Count||Convert.ToHexString(sha.Hash!)!=seal.Digest)
                throw new InvalidDataException("审计归档与数据库记录不一致");
        }else{
            // Restore into a separate review table only. Read and hash the same stream inside the transaction.
            await using var tx=await c.BeginTransactionAsync(token);
            await Query(c,"""
                CREATE TABLE IF NOT EXISTS station_audit_recovery (
                   day date NOT NULL,seq bigint NOT NULL,record jsonb NOT NULL,PRIMARY KEY(day,seq))
                """);
            await using var source=File.OpenRead(file);
            using var sha=SHA256.Create();
            using var signed=new CryptoStream(source,sha,CryptoStreamMode.Read);
            using var reader=new StreamReader(signed,new UTF8Encoding(false,true));
            long count=0;
            while(await reader.ReadLineAsync(token) is string line){
                using var json=JsonDocument.Parse(line);
                var item=json.RootElement;
                if(item.GetProperty("at").GetDateTimeOffset().UtcDateTime.Date!=date)
                    throw new InvalidDataException("归档日期不一致");
                await Query(c,"INSERT INTO station_audit_recovery VALUES(@p0::date,@p1,@p2::jsonb)",
                    DateOnly.FromDateTime(date),item.GetProperty("seq").GetInt64(),line);
                count++;
            }
            if(count!=seal.Count||Convert.ToHexString(sha.Hash!)!=seal.Digest)throw new InvalidDataException("恢复校验失败");
            await tx.CommitAsync(token);
        }
        Console.WriteLine($"审计 {day} 共 {seal.Count} 条，校验通过。");
    }

    public static async Task Run(NpgsqlDataSource db,string[] args,CancellationToken token=default)
    {
        if(args.Length!=2||!DateOnly.TryParseExact(args[1],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day))
            throw new ArgumentException("请指定 UTC 日期 yyyy-MM-dd");
        var date=day.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc);
        if(date>=DateTime.UtcNow.Date)throw new ArgumentException("只可归档已经结束的 UTC 日期");
        await using var c=await db.OpenConnectionAsync(token);
        await Query(c,"SET TIME ZONE 'UTC'");
        if(args[0]=="audit-snapshot")await Export(c,args[1],date,token);
        await Verify(c,args[1],date,args[0]=="audit-restore",token);
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("STATION_AUDIT_DIR")))return;
        DateTime? last=null;
        while(!token.IsCancellationRequested){
            var day=DateTime.UtcNow.Date.AddDays(-1);
            if(day!=last&&DateTime.UtcNow.TimeOfDay>=TimeSpan.FromMinutes(10)){
                try{
                    await Run(db,["audit-snapshot",day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)],token);
                    last=day;
                }catch(Exception ex) when (!token.IsCancellationRequested){
                    log.LogError("审计归档或核验失败 {Day} {Type}",day,ex.GetType().Name);
                    try{
                        await using var c=await db.OpenConnectionAsync(token);
                        await Query(c,"""
                            INSERT INTO station_audit(actor,role,operation,target,reason)
                            VALUES('audit-archive','system','audit.integrity.failed',@p0,@p1)
                            """,day.ToString("yyyy-MM-dd"),ex.GetType().Name);
                    }catch(Exception failure) when (!token.IsCancellationRequested){
                        log.LogError("归档告警暂时无法写入审计库 {Type}",failure.GetType().Name);
                    }
                }
            }
            await Task.Delay(TimeSpan.FromMinutes(30),token);
        }
    }
}
