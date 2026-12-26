# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory=$true)][string]$Dotnet,[Parameter(Mandatory=$true)][string]$Scratch,[Parameter(Mandatory=$true)][string]$ReferenceExe)
$ErrorActionPreference='Stop'
if(!$env:STATION_DB){throw 'Set a disposable STATION_DB'}
$package=Split-Path $PSScriptRoot
$center=Join-Path $package 'bin/center'
$assembly=Join-Path $center 'Station.Center.dll'
$nodeExe=Join-Path $package 'bin/Station.Node.exe'
$run=Join-Path (Get-Item -LiteralPath $Scratch).FullName ("multi-host-"+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory $run
$base='http://127.0.0.1:25152'
$workers=@()
$centerProc=$null
$hostProc=$null
function JsonFile($path,$content){
 [IO.File]::WriteAllText($path,($content|ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
}
function Api($worker,$route,$body){
 $headers=@{Authorization="Bearer "+$worker.owner}
 $requestOptions=@{Uri=$base+$route;Headers=$headers;TimeoutSec=3;UseBasicParsing=$true}
 if($null -ne $body){$requestOptions.Method='Post';$requestOptions.ContentType='application/json';$requestOptions.Body=$body|ConvertTo-Json -Compress}
 $result=Invoke-WebRequest @requestOptions
 if($result.Content){$result.Content|ConvertFrom-Json}
}
function Wait-Check([scriptblock]$condition,[string]$description,[int]$limit=27){
 $until=[DateTime]::UtcNow.AddSeconds($limit)
 do{
  try{if(& $condition){return}}catch{}
  Start-Sleep -Milliseconds 350
 }while([DateTime]::UtcNow -lt $until)
 throw "Timeout: $description"
}
function Denied([int]$status,[scriptblock]$operation){
 $code=200
 try{$null=& $operation}catch{if(!$_.Exception.Response){throw};$code=[int]$_.Exception.Response.StatusCode}
 if($code -ne $status){throw "Expected $status, got $code"}
}
try{
 & $Dotnet $assembly migrate
 if($LASTEXITCODE){throw 'Migration failed'}
 for($i=0;$i -lt 2;$i++){
  $mode=if($i -eq 0){'platform'}else{'managed'}
  $id=[guid]::NewGuid().ToString()
  $owner=(& $Dotnet $assembly provision $id "Host smoke $mode" 'Tester' owner classified|Select-Object -Last 1).Trim()
  $node=(& $Dotnet $assembly node-key $id |Select-Object -Last 1).Trim()
  $game=Join-Path $run "game-$i"
  $null=New-Item -ItemType Directory (Join-Path $game 'SCP Classified Site_Data'),(Join-Path $game 'Plugins') -Force
  Copy-Item -LiteralPath $ReferenceExe -Destination (Join-Path $game 'SCP Classified Site.exe')
  $tokenFile=Join-Path $run "secret-$i.token"
  [IO.File]::WriteAllText($tokenFile,$node)
  $profile=Join-Path $run "profile-$i.json"
  $config=@{ServerId=$id;Center=$base;GameRoot=$game;GamePort=(18080+$i);Mode=$mode;NodeTokenFile=$tokenFile;CacheRoot=(Join-Path $run 'cache')}
  JsonFile $profile $config
  $workers+=@{id=$id;owner=$owner;path=$profile;game=$game;mode=$mode;config=$config}
 }
 $manifest=Join-Path $run 'host.json'
 JsonFile $manifest @($workers[0].path,$workers[1].path)
 & $nodeExe check-host $manifest
 if($LASTEXITCODE){throw 'Valid manifest rejected'}
 $duplicate=Join-Path $run 'duplicate.json'
 $other=$workers[1].config.Clone()
 $other.GameRoot=$workers[0].game
 JsonFile $duplicate $other
 $badHost=Join-Path $run 'bad-host.json'
 JsonFile $badHost @($workers[0].path,$duplicate)
 $reject=Start-Process -FilePath $nodeExe -ArgumentList @('check-host',('"' + $badHost + '"')) -PassThru -Wait -WindowStyle Hidden -RedirectStandardError (Join-Path $run 'duplicate-root.log')
 if($reject.ExitCode -ne 1){throw 'Duplicate game root was accepted'}
 $other.GameRoot=$workers[1].game
 $other.GamePort=$workers[0].config.GamePort
 JsonFile $duplicate $other
 $reject=Start-Process -FilePath $nodeExe -ArgumentList @('check-host',('"' + $badHost + '"')) -PassThru -Wait -WindowStyle Hidden -RedirectStandardError (Join-Path $run 'duplicate-port.log')
 if($reject.ExitCode -ne 1){throw 'Duplicate game port was accepted'}
 $centerProc=Start-Process -FilePath $Dotnet -ArgumentList @('Station.Center.dll','--urls',$base) -WorkingDirectory $center -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $run 'center.log')
 $start=[Diagnostics.ProcessStartInfo]::new($nodeExe,('host "'+$manifest+'"'))
 $start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true
 $hostProc=[Diagnostics.Process]::Start($start)
 foreach($w in $workers){
  Wait-Check { $servers=Api $w '/api/servers' $null; $servers.process_owner -contains $w.mode } "registration for $($w.mode)"
  $bridge=Join-Path $w.game 'StationBridge'
  $policy=Join-Path $bridge 'policy.txt'
  Wait-Check { Test-Path -LiteralPath $policy } "policy for $($w.mode)"
  $boot=[guid]::NewGuid().ToString()
  $digest=(Get-Content -LiteralPath $policy -TotalCount 1).Trim()
  $now=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
  $telemetry=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("station-live-v1`t1`t$now`t0`t0.8.0`n"))
  [IO.File]::WriteAllText((Join-Path $bridge 'receipt.txt'),"$boot $digest 0 1 $telemetry`nstation-file-end`n")
  Wait-Check { (Api $w ("/api/servers/"+$w.id+"/live") $null).snapshot.boot -eq $boot } "scope of $($w.mode) receipt"
 }
 $a=$workers[0];$b=$workers[1]
 Denied 409 {Api $a ("/api/servers/"+$a.id+"/process") @{desired='running';reason='Platform must own the process'}}
 Denied 409 {Api $a ("/api/servers/"+$a.id+"/release") @{reason='Platform handles DLL deployment'}}
 Denied 403 {Api $a ("/api/servers/"+$b.id+"/live") $null}
 $null=Api $b ("/api/servers/"+$b.id+"/process") @{desired='stopped';reason='Managed instance accepts desired state'}
 $hostProc.StandardInput.WriteLine('stop')
 $hostProc.StandardInput.Flush()
 if(!$hostProc.WaitForExit(12000)){throw 'Host failed to stop workers'}
 foreach($w in $workers){
  Wait-Check {
   $lock=[IO.File]::Open((Join-Path $w.game '.station-root.lock'),[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
   $lock.Dispose();$true
  } 'worker left the root locked'
 }
 'PASS: one Windows host, two node workers, isolated roots and receipts, duplicate root and port rejected, platform actions blocked, managed stop accepted, clean host shutdown.'
}finally{
 if($hostProc -and !$hostProc.HasExited){
  try{$hostProc.StandardInput.WriteLine('stop');$hostProc.StandardInput.Flush()}catch{}
  if(!$hostProc.WaitForExit(12000)){$hostProc.Kill()}
 }
 if($centerProc -and !$centerProc.HasExited){$centerProc.Kill();$centerProc.WaitForExit()}
}
