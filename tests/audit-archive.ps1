# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param(
    [Parameter(Mandatory=$true)][string]$Dotnet,
    [Parameter(Mandatory=$true)][string]$Center,
    [Parameter(Mandatory=$true)][string]$Scratch
)
$ErrorActionPreference='Stop'
if($env:STATION_DB -notmatch '^Host=127\.0\.0\.1;Port=25473;Database=d52_[a-f0-9]+;'){
    throw 'Use a new disposable local database'
}
$run=(New-Item -ItemType Directory -Path (Join-Path $Scratch ('audit-'+[guid]::NewGuid().ToString('N')))).FullName
$assembly=Join-Path $Center 'Station.Center.dll'
$env:STATION_AUDIT_DIR=Join-Path $run 'archive'
$env:STATION_AUDIT_SIGN_KEY=Join-Path $run 'disposable-key.pem'
$env:STATION_AUDIT_VERIFY_KEY=Join-Path $run 'public.pem'
$key=[System.Security.Cryptography.ECDsa]::Create()
try{
    $key.ExportPkcs8PrivateKeyPem() | Set-Content -LiteralPath $env:STATION_AUDIT_SIGN_KEY
    $key.ExportSubjectPublicKeyInfoPem() | Set-Content -LiteralPath $env:STATION_AUDIT_VERIFY_KEY
    & $Dotnet $assembly migrate
    if($LASTEXITCODE){throw 'migration failed'}
    $npgsql=Join-Path $Center 'Npgsql.dll'
    $xml=[Security.SecurityElement]::Escape($npgsql)
    @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App"/><Reference Include="Npgsql"><HintPath>$xml</HintPath></Reference></ItemGroup></Project>
"@ | Set-Content -LiteralPath (Join-Path $run 'check.csproj')
    @'
using Npgsql;
await using var c=new NpgsqlConnection(Environment.GetEnvironmentVariable("STATION_DB"));
await c.OpenAsync();
await new NpgsqlCommand("SET TIME ZONE 'UTC'",c).ExecuteNonQueryAsync();
async Task Run(string text){ await using var cmd=new NpgsqlCommand(text,c);await cmd.ExecuteNonQueryAsync(); }
if(args.Length==0){
  await Run("""
    INSERT INTO station_audit(at,actor,role,operation,reason)
    VALUES ('2025-03-04T10:00:00Z','test','owner','warning.create','测试一'),
           ('2025-03-04T10:01:00Z','test','owner','warning.revoke','测试二')
    """);
  foreach(var sql in new[]{"UPDATE station_audit SET target='x'","DELETE FROM station_audit","TRUNCATE station_audit"}){
    try{await Run(sql);throw new Exception("Mutation accepted");}
    catch(PostgresException e) when(e.MessageText=="audit is append-only"){}
  }
}else{
  await using var cmd=new NpgsqlCommand("SELECT count(*) FROM station_audit_recovery r JOIN station_audit a USING(seq) WHERE r.record=to_jsonb(a)",c);
  if((long)(await cmd.ExecuteScalarAsync())!=2)throw new Exception("Restored records differ");
}
'@ | Set-Content -LiteralPath (Join-Path $run 'Program.cs')
    & $Dotnet run --project $run
    if($LASTEXITCODE){throw 'database protection check failed'}
    foreach($action in @('audit-snapshot','audit-snapshot','audit-verify','audit-restore')){
        & $Dotnet $assembly $action 2025-03-04
        if($LASTEXITCODE){throw "Failure at $action"}
    }
    & $Dotnet run --project $run --no-build -- compare
    if($LASTEXITCODE){throw 'restore mismatch'}
    $copy=Join-Path $run 'invalid'
    Copy-Item -LiteralPath $env:STATION_AUDIT_DIR -Destination $copy -Recurse
    $env:STATION_AUDIT_DIR=$copy
    Add-Content -LiteralPath (Join-Path $copy '2025-03-04/audit.jsonl') -Value '{}'
    & $Dotnet $assembly audit-verify 2025-03-04 2> (Join-Path $run 'expected-failure.txt')
    if(!$LASTEXITCODE){throw 'accepted modified archive'}
    Write-Output 'PASS: update/delete/truncate refused, signed snapshot, repeat reconciliation, exact isolated restore, changed archive rejected.'
}finally{
    $key.Dispose()
    if(Test-Path -LiteralPath $env:STATION_AUDIT_SIGN_KEY){Remove-Item -LiteralPath $env:STATION_AUDIT_SIGN_KEY}
    Remove-Item Env:STATION_AUDIT_DIR,Env:STATION_AUDIT_SIGN_KEY,Env:STATION_AUDIT_VERIFY_KEY
}
