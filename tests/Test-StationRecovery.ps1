# SPDX-FileCopyrightText: 2027 CNKD
# SPDX-License-Identifier: Apache-2.0
# Run with the published center and a local PostgreSQL toolchain on Windows.
# Only synthetic data is created. Never open, stop or overwrite an existing cluster.
param(
    [Parameter(Mandatory)][string]$PostgresBin,
    [Parameter(Mandatory)][string]$Dotnet,
    [Parameter(Mandatory)][string]$Center,
    [Parameter(Mandatory)][string]$PreviousCenter,
    [Parameter(Mandatory)][string]$Scratch
)
$ErrorActionPreference='Stop'
$Dotnet=(Resolve-Path -LiteralPath $Dotnet).Path
$pg=(Resolve-Path -LiteralPath $PostgresBin).Path
$now=(Resolve-Path -LiteralPath (Join-Path $Center 'Station.Center.dll')).Path
$previous=(Resolve-Path -LiteralPath (Join-Path $PreviousCenter 'Station.Center.dll')).Path
if((Get-FileHash $now).Hash -eq (Get-FileHash $previous).Hash){throw 'A separate earlier program is required.'}
$testRoot=(New-Item -ItemType Directory -Path (Join-Path $Scratch ('restore-test-'+[guid]::NewGuid().ToString('N')))).FullName
$source=Join-Path $testRoot 'fixture'
$dest=Join-Path $testRoot 'recovered'
$pwFile=Join-Path $testRoot 'init-only.tmp'
$oldDb=$env:STATION_DB
$oldPort=$env:STATION_TEST_PORT
$oldEnv=$env:ASPNETCORE_ENVIRONMENT
$watch=[Diagnostics.Stopwatch]::StartNew()
function Get-StationTestPort {
    $socket=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    try{$socket.Start();return $socket.LocalEndpoint.Port}finally{$socket.Stop()}
}
$port=Get-StationTestPort
function Start-StationTestDatabase([string]$Folder){
    & "$pg/pg_ctl.exe" -D $Folder -o "-h 127.0.0.1 -p $port" -l "$testRoot/postgres.log" -w start
    if($LASTEXITCODE){throw 'Test database did not start.'}
}
function Stop-StationTestDatabase([string]$Folder){
    & "$pg/pg_ctl.exe" -D $Folder -m fast -w stop
    if($LASTEXITCODE){throw 'Failed to stop the test database.'}
}
function Read-StationAppeals([string]$File){
    $address='http://127.0.0.1:'+(Get-StationTestPort)
    $log=Join-Path $testRoot ([guid]::NewGuid().ToString('N')+'.log')
    $service=Start-Process -FilePath $Dotnet -ArgumentList @('Station.Center.dll','--urls',$address) -WorkingDirectory (Split-Path $File) -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError ($log+'.err')
    try{
        for($i=0;$i -lt 60;$i++){
            if($service.HasExited){throw 'Test center exited.'}
            try{
                $items=Invoke-RestMethod -Uri "$address/api/appeals" -Headers @{Authorization="Bearer $reviewer"} -TimeoutSec 4
                return ($items | Sort-Object id | Select-Object id,penalty_id,player,status,decision,outcome | ConvertTo-Json -Compress)
            }catch{if($i -eq 59){throw};Start-Sleep -Milliseconds 250}
        }
    }finally{if(!$service.HasExited){Stop-Process -InputObject $service;$service.WaitForExit()}}
}
try{
    $env:ASPNETCORE_ENVIRONMENT='Development'
    $pw=[guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText($pwFile,$pw,[Text.Encoding]::ASCII)
    try{
        & "$pg/initdb.exe" -D $source --username=station_fixture --auth=scram-sha-256 "--pwfile=$pwFile" --encoding=UTF8 --locale=C *> "$testRoot/init.log"
        if($LASTEXITCODE){throw 'Cannot initialize isolated cluster.'}
    }finally{Remove-Item -LiteralPath $pwFile -ErrorAction SilentlyContinue}
    $env:STATION_DB="Host=127.0.0.1;Port=$port;Username=station_fixture;Password=$pw;Database=postgres;Pooling=false"
    Start-StationTestDatabase $source
    try{
        $env:STATION_TEST_PORT=Get-StationTestPort
        & node (Join-Path $PSScriptRoot 'integration.mjs') $Dotnet $now *> "$testRoot/integration.log"
        if($LASTEXITCODE){throw 'Synthetic integration suite failed.'}
        $reviewer=(& $Dotnet $now reviewer 'Recovery QA'|Select-Object -Last 1).Trim()
        if($LASTEXITCODE -or !$reviewer){throw 'Missing synthetic reviewer.'}
        $before=Read-StationAppeals $now
        if(!$before -or $before -notmatch 'closed'){throw 'Expected a completed appeal and a penalty.'}
    }finally{Stop-StationTestDatabase $source}
    Copy-Item -LiteralPath $source -Destination $dest -Recurse
    Start-StationTestDatabase $dest
    try{
        if((Read-StationAppeals $previous) -ne $before){throw 'Earlier program cannot read the recovered appeal.'}
        & $Dotnet $now migrate *> "$testRoot/remigrate.log"
        if($LASTEXITCODE){throw 'Schema reapplication failed.'}
        if((Read-StationAppeals $now) -ne $before){throw 'Current version cannot read the recovered appeal.'}
        Write-Output ('PASS: cold restore, earlier and current center read the same closed appeal, linkage and decision in '+[int]$watch.Elapsed.TotalSeconds+' s')
    }finally{Stop-StationTestDatabase $dest}
}finally{
    $env:STATION_DB=$oldDb
    $env:STATION_TEST_PORT=$oldPort
    $env:ASPNETCORE_ENVIRONMENT=$oldEnv
    Write-Output $testRoot
}
