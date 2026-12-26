# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory=$true)][string]$Dotnet,[Parameter(Mandatory=$true)][string]$Scratch,[string]$Center)
$ErrorActionPreference='Stop'
$env:PSModulePath=Join-Path $PSHOME "Modules"
Import-Module -Name (Join-Path $PSHOME "Modules/Microsoft.PowerShell.Security/Microsoft.PowerShell.Security.psd1")
if(!$env:STATION_DB){throw 'Set a disposable STATION_DB'}
$package=Split-Path $PSScriptRoot
$centerDir=if($Center){(Resolve-Path -LiteralPath $Center).Path}else{Join-Path $package 'bin/center'}
$centerDll=Join-Path $centerDir 'Station.Center.dll'
$serverId=[guid]::NewGuid().ToString()
$root=Join-Path $Scratch ("station-ops-"+$serverId)
$null=New-Item -ItemType Directory -Path $root
$plugins=(New-Item -ItemType Directory -Path (Join-Path $root 'Plugins')).FullName
$nodeLog=Join-Path $root 'node.log'
$processes=@()
$certs=@()
$fixture=Join-Path $root 'CrashFixture.exe'
$loopback='http://127.0.0.1:25150'
function Invoke-Center([string]$Token,[string]$Route,$Payload){
 $arg=@{Uri=$loopback+$Route;Headers=@{Authorization="Bearer $Token"};UseBasicParsing=$true;TimeoutSec=6}
 if($null -ne $Payload){$arg.Method='Post';$arg.ContentType='application/json; charset=utf-8';$arg.Body=[Text.Encoding]::UTF8.GetBytes(($Payload|ConvertTo-Json -Depth 6 -Compress))}
 $response=Invoke-WebRequest @arg
 if($response.Content){$response.Content|ConvertFrom-Json}
}
function Wait-For([scriptblock]$Check,[string]$Name,[int]$Seconds=35){
 $deadline=[DateTime]::UtcNow.AddSeconds($Seconds)
 do { try{if((& $Check)){return}}catch{};Start-Sleep -Milliseconds 350 }while([DateTime]::UtcNow -lt $deadline)
 foreach($log in @($nodeLog,(Join-Path $root "center.err"),(Join-Path $root "center.out"))){if(Test-Path $log){Get-Content $log -Tail 8}}
 throw "Timed out: $Name"
}
function Expect-Status([int]$Status,[scriptblock]$Call){
 $observed=200
 try{$null=& $Call}catch{if(!$_.Exception.Response){throw};$observed=[int]$_.Exception.Response.StatusCode}
 if($observed -ne $Status){throw "Expected $Status but got $observed"}
}
try {
 & $Dotnet $centerDll migrate
 if($LASTEXITCODE){throw 'migration failed'}
 $owner=(& $Dotnet $centerDll provision $serverId 'Ops Classified' 'Ops owner' owner classified | Select-Object -Last 1)
 $manager=(& $Dotnet $centerDll provision $serverId 'Ops Classified' 'Ops manager' manager classified | Select-Object -Last 1)
 $env:STATION_NODE_TOKEN=(& $Dotnet $centerDll node-key $serverId | Select-Object -Last 1)
 foreach($kind in @('node','release')){
  $certs+=New-SelfSignedCertificate -Type Custom -Subject ("CN=Station-Ops-"+$kind+"-"+$serverId) -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddDays(1) -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.1,1.3.6.1.5.5.7.3.2')
 }
 $releaseCert=$certs[1]
 $env:STATION_RELEASE_PUBLIC_CERT=Join-Path $root 'release.cer'
 [IO.File]::WriteAllBytes($env:STATION_RELEASE_PUBLIC_CERT,$releaseCert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))
 $processes+=Start-Process -FilePath $Dotnet -ArgumentList @('Station.Center.dll','--urls',$loopback) -WorkingDirectory $centerDir -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $root "center.err") -RedirectStandardOutput (Join-Path $root "center.out")
 Wait-For { @(Invoke-Center $owner '/api/servers' $null).Count -gt 0 } 'center ready' 15
 $scope='/api/servers/'+$serverId
 Expect-Status 403 {Invoke-Center $manager "$scope/process" @{desired='running';reason='unauthorized'}}
 Expect-Status 401 {Invoke-Center $owner "/node/$serverId/process" $null}
 Add-Type -OutputType ConsoleApplication -OutputAssembly $fixture -TypeDefinition @"
using System;
using System.IO;
using System.Threading;
public class CrashFixture {
 public static int Main(){
   File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture-runs.txt"),"start\n");
   Thread.Sleep(850); return 19;
 }
}
"@
 $target=Join-Path $plugins 'Station.Game.Classified.dll'
 $plugin=if($env:STATION_TEST_PLUGIN){$env:STATION_TEST_PLUGIN}else{Join-Path $package 'bin/Station.Game.Classified.dll'}
 Copy-Item -LiteralPath $plugin -Destination $target
 $prior=(Get-FileHash -LiteralPath $target).Hash
 $original=[IO.File]::ReadAllBytes($target)
 $data=[byte[]]($original+[byte]23)
 $sha=[Security.Cryptography.SHA256]::Create()
 function HexHash([byte[]]$Bytes){[BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-','')}
 $digest=HexHash $data
 $env:STATION_SERVER_ID=$serverId
 $env:STATION_GAME_KIND='classified'
 $env:STATION_CENTER=$loopback
 $env:STATION_GAME_SID=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
 $env:STATION_CERT=$certs[0].Thumbprint
 $env:STATION_PEER_SHA256=HexHash $certs[0].RawData
 $env:STATION_GAME_EXE=$fixture
 $env:STATION_GAME_ARGS=''
 $env:STATION_CACHE_DIR=Join-Path $root 'cache'
 $env:STATION_PLUGIN_DIR=$plugins
 $manifest="station-release-v1`nclassified`n0.2.1`n$digest`n$($data.Length)`n"
 $rsa=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($releaseCert)
 try{$signature=[Convert]::ToBase64String($rsa.SignData([Text.Encoding]::ASCII.GetBytes($manifest),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1))}finally{$rsa.Dispose()}
 $upload=@{content=[Convert]::ToBase64String($data);signature=$signature;version='0.2.1';reason='maintenance rollout'}
 $bad=$upload.Clone();$bad.version='0.9.9'
 Expect-Status 400 {Invoke-Center $owner "$scope/release" $bad}
 Expect-Status 403 {Invoke-Center $manager "$scope/release" $upload}
 $first=Invoke-Center $owner "$scope/release" $upload
 $paused=Invoke-Center $owner "$scope/rollout" @{action='pause';revision=$first.version}
 if($paused.status -ne 'paused'){throw 'Undelivered task did not pause'}
 Expect-Status 409 {Invoke-Center $owner "$scope/rollout" @{action='cancel';revision=$first.version}}
 $cancelled=Invoke-Center $owner "$scope/rollout" @{action='cancel';revision=$paused.revision}
 if($cancelled.status -ne 'cancelled'){throw 'Paused task did not cancel'}
 $noTask=Invoke-WebRequest -UseBasicParsing -Uri "$loopback/node/$serverId/rollout" -Headers @{Authorization="Bearer $env:STATION_NODE_TOKEN"}
 if($noTask.StatusCode -ne 204){throw 'Cancelled task still deliverable'}
 [IO.File]::WriteAllBytes($target+'.previous',[byte[]]@(42,43,44))
 $nodeExe=if($env:STATION_TEST_NODE){$env:STATION_TEST_NODE}else{Join-Path $package 'bin/Station.Node.exe'}
 $processes+=Start-Process -FilePath $nodeExe -WindowStyle Hidden -PassThru -RedirectStandardError $nodeLog
 $null=Invoke-Center $owner "$scope/process" @{desired='running';reason='test crash restart'}
 $null=Invoke-Center $owner "$scope/release" $upload
 Wait-For { (Invoke-Center $owner "$scope/rollout" $null).status -eq 'waiting_stop' } 'rollout waits for stop'
 if((Get-FileHash -LiteralPath $target).Hash -ne $prior){throw 'Running instance was overwritten'}
 if((Test-Path -LiteralPath ($target+'.previous')) -or [IO.File]::ReadAllBytes((Join-Path $root 'Station/Backups/Station.Game.Classified.dll.previous')).Length -ne 3){throw 'Legacy backup migration failed'}
 Wait-For { (Invoke-Center $owner '/api/servers' $null).process_status -contains 'restart_limit' } 'three-crash latch' 45
 if(@(Get-Content (Join-Path $root 'fixture-runs.txt')).Count -ne 3){throw 'Unexpected launch count'}
 $null=Invoke-Center $owner "$scope/process" @{desired='stopped';reason='maintenance stop'}
 Wait-For { (Invoke-Center $owner "$scope/rollout" $null).status -eq 'installed' } 'signed release installed'
 if((Get-FileHash -LiteralPath $target).Hash -ne $digest){throw 'Incorrect release contents'}
 if((Get-FileHash -LiteralPath (Join-Path $root 'Station/Backups/Station.Game.Classified.dll.previous')).Hash -ne $prior){throw 'Incorrect backup'}
 $null=Invoke-Center $owner "$scope/rollback" @{reason='maintenance rollback'}
 Wait-For { (Invoke-Center $owner "$scope/rollout" $null).status -eq 'rolled_back' } 'manual rollback'
 if((Get-FileHash -LiteralPath $target).Hash -ne $prior){throw 'Rollback bytes changed'}
 if(@(Get-Content (Join-Path $root 'fixture-runs.txt')).Count -ne 3){throw 'Stopped instance restarted'}
 $null=Invoke-Center $owner "$scope/release" $upload
 Wait-For { (Invoke-Center $owner "$scope/rollout" $null).status -eq 'installed' } 'second install'
 $null=Invoke-Center $owner "$scope/process" @{desired='running';reset=$true;reason='validate startup after update'}
 $nodeData=Join-Path $env:STATION_CACHE_DIR (($serverId -replace '-',''))
 $stateFile=Join-Path $nodeData 'supervisor.json'
 $rolloutFile=Join-Path $nodeData 'rollout.json'
 Wait-For { (Get-Content -Raw -LiteralPath $stateFile|ConvertFrom-Json).Desired -eq 'running' } 'start delivered to node'
 $processes[0].Kill();$processes[0].WaitForExit()
 Wait-For { (Get-Content -Raw -LiteralPath $rolloutFile|ConvertFrom-Json).Status -eq 'auto_rolled_back' } 'automatic rollback while the center is offline' 45
 $processes+=Start-Process -FilePath $Dotnet -ArgumentList @('Station.Center.dll','--urls',$loopback) -WorkingDirectory $centerDir -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $root "restart.err") -RedirectStandardOutput (Join-Path $root "restart.out")
 Wait-For { (Invoke-Center $owner "$scope/rollout" $null).status -eq 'auto_rolled_back' } 'rollback receipt after reconnect'
 if((Get-FileHash -LiteralPath $target).Hash -ne $prior){throw 'Automatic rollback bytes changed'}
 if(@(Get-Content (Join-Path $root 'fixture-runs.txt')).Count -ne 6){throw 'Updated instance did not stop after three launches'}
 $audit=@(Invoke-Center $owner "$scope/audit" $null)
 foreach($check in @('process.desired','process.observed','release.publish','release.result','release.rollback')){
  if($audit.operation -notcontains $check){throw "Missing audit $check"}
 }
 'PASS: real node launch, restart cap, planned stop, rejected signatures, stopped-only signed swap, exact manual and disconnected automatic rollback, audit'
}finally{
 foreach($proc in $processes){if(!$proc.HasExited){$proc.Kill();$proc.WaitForExit()}}
 foreach($cert in $certs){Remove-Item -LiteralPath ("Cert:\CurrentUser\My\"+$cert.Thumbprint) -DeleteKey}
}





