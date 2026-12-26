# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory=$true)][string]$Dotnet,[Parameter(Mandatory=$true)][string]$GameRoot,[Parameter(Mandatory=$true)][string]$Scratch,[int]$ExistingGamePid,[string]$ExpectedUid,[guid]$ExpectedSession,[switch]$PanelDirect,[switch]$CheckRounds)
$ErrorActionPreference='Stop'
if($ExistingGamePid -and ($ExpectedUid -notmatch '^[1-9][0-9]*$' -or !$ExpectedSession -or $ExpectedSession -eq [guid]::Empty)){
  throw 'Specify the exact isolated test UID and session before using a running game.'
}
if(!$env:STATION_DB){throw 'Set a disposable STATION_DB'}
$root=(Get-Item -LiteralPath $GameRoot).FullName
$isolated=(Get-Item -LiteralPath $Scratch).FullName.TrimEnd('\')+'\'
if(!$root.StartsWith($isolated,[StringComparison]::OrdinalIgnoreCase)){throw 'Use an extracted test server inside Scratch'}
$package=Split-Path $PSScriptRoot
$center=if($env:STATION_TEST_CENTER){$env:STATION_TEST_CENTER}else{Join-Path $package 'bin/center'}
$plugin=if($env:STATION_TEST_PLUGIN){$env:STATION_TEST_PLUGIN}else{Join-Path $package 'bin/Station.Game.Classified.dll'}
$pluginVersion=if($env:STATION_TEST_PLUGIN_VERSION){$env:STATION_TEST_PLUGIN_VERSION}else{[Reflection.AssemblyName]::GetAssemblyName($plugin).Version.ToString(3)}
$nodeExe=if($env:STATION_TEST_NODE){$env:STATION_TEST_NODE}else{Join-Path $package 'bin/Station.Node.exe'}
$assembly=Join-Path $center 'Station.Center.dll'
$rootBin=Join-Path $root 'SCP Classified Site.exe'
$uuid=[guid]::NewGuid().ToString()
$base='http://127.0.0.1:25151'
$run=Join-Path $isolated ("classified-smoke-"+$uuid)
$null=New-Item -ItemType Directory $run
$apps=@()
$directFile=Join-Path $root 'Station/direct.txt'
$createdDirect=$false
if($CheckRounds){
  $cfg=Get-Content -Raw -LiteralPath (Join-Path $root 'config.ini')
  if($ExistingGamePid -or $cfg -notmatch '(?m)^isPrivate: true\s*$' -or $cfg -notmatch '(?m)^start_round_minimum_players: 0\s*$'){
    throw 'Round regression requires a private disposable game configured for zero players'
  }
}
if($PanelDirect -and ($ExistingGamePid -or (Test-Path -LiteralPath $directFile))){throw 'Use a fresh game without existing panel credentials'}
try{
  if(!$ExistingGamePid){Copy-Item -LiteralPath $plugin -Destination (Join-Path $root 'Plugins') -Force}
  & $Dotnet $assembly migrate
  if($LASTEXITCODE){throw 'migration failed'}
  $owner=(& $Dotnet $assembly provision $uuid 'Classified runtime smoke' 'Tester' owner classified | select -Last 1).Trim()
  $env:STATION_NODE_TOKEN=(& $Dotnet $assembly node-key $uuid | select -Last 1).Trim()
  $env:STATION_SERVER_ID=$uuid
  $env:STATION_CENTER=$base
  $env:STATION_CLASSIFIED_ROOT=$root
  $env:STATION_CACHE_DIR=Join-Path $run 'cache'
  $env:STATION_GAME_SID=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  $apps+=Start-Process -FilePath $Dotnet -ArgumentList @('Station.Center.dll','--urls',$base) -WorkingDirectory $center -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $run 'center.log')
  if($PanelDirect){
    $env:NO_PROXY='127.0.0.1,localhost'
    $null=New-Item -Path (Split-Path $directFile) -ItemType Directory -Force
    [IO.File]::WriteAllLines($directFile,[string[]]@($base.Replace("127.0.0.1","localhost"),$uuid,$env:STATION_NODE_TOKEN),[Text.UTF8Encoding]::new($false))
    $createdDirect=$true
  }else{
  $apps+=Start-Process -FilePath $nodeExe -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $run 'status.log') -RedirectStandardError (Join-Path $run 'node.log')
  }
  $gameLog=Join-Path $run 'unity.log'
  if($ExistingGamePid){
    $game=Get-Process -Id $ExistingGamePid
    if($game.Path -ne $rootBin){throw 'Existing game process does not belong to this test server'}
  }else{
    $game=Start-Process -FilePath $rootBin -WorkingDirectory $root -ArgumentList @('-batchmode','-nographics','-logFile',('"' + $gameLog + '"')) -WindowStyle Hidden -PassThru
    $apps+=$game
  }
  $deadline=[DateTime]::UtcNow.AddSeconds(34)
  do{
    try{
      $r=Invoke-RestMethod -Uri "$base/api/servers/$uuid/live" -Headers @{Authorization="Bearer $owner"} -TimeoutSec 2
      if($r.snapshot.current -and $r.snapshot.plugin_version -eq $pluginVersion){
        if($PanelDirect){'PASS: real Classified game thread reached the center with no node EXE.'}else{"PASS: real Classified server, SILEX plugin, root bridge, real node EXE and center game-thread heartbeat."}
        break
      }
    }catch{}
    if($game.HasExited){break}
    Start-Sleep -Milliseconds 500
  }while([DateTime]::UtcNow -lt $deadline)
  if(!$r.snapshot.current -or $r.snapshot.plugin_version -ne $pluginVersion){throw 'No game-thread heartbeat'}
  function Wait-Check([scriptblock]$check,[string]$failure,[int]$secs=30){
    $end=[DateTime]::UtcNow.AddSeconds($secs)
    do{try{if(& $check){return}}catch{};Start-Sleep -Milliseconds 350}while([DateTime]::UtcNow -lt $end)
    throw $failure
  }
  if([version]$pluginVersion -ge [version]'0.9.3'){
    $script:states=$null
    Wait-Check {
      $snapshot=(Invoke-RestMethod -Uri "$base/api/servers/$uuid/live" -Headers @{Authorization="Bearer $owner"} -TimeoutSec 2).snapshot
      $script:states=ConvertFrom-Json -InputObject ([string]$snapshot.game_state)
      $snapshot.current -and $script:states.round -in @('waiting','started') -and
        $script:states.warhead -notin @($null,'unavailable') -and $script:states.decontamination -notin @($null,'unavailable')
    } 'The real game did not expose its round, warhead or decontamination state after map load'
    foreach($name in 'round','warhead','decontamination','power'){
      if($null -eq $script:states.$name){throw "No real snapshot for $name"}
      "REAL STATE: $name = $($script:states.$name)"
    }
  }
  $liveUrl="$base/api/servers/$uuid/live"
  if($CheckRounds){
    $boots=@{}
    $deadline=[DateTime]::UtcNow.AddSeconds(155)
    while($boots.Count -lt 3 -and [DateTime]::UtcNow -lt $deadline){
      if($game.HasExited){throw "Unexpected game exit during round change: $($game.ExitCode)"}
      $snap=(Invoke-RestMethod -Uri $liveUrl -Headers @{Authorization="Bearer $owner"} -TimeoutSec 2).snapshot
      if($snap.current -and $snap.boot -and $snap.plugin_version -eq $pluginVersion){
        $state=([string]$snap.game_state | ConvertFrom-Json).round
        if($state -eq 'started' -and !$boots.ContainsKey($snap.boot)){
          $boots[$snap.boot]=$true
          Write-Host "Confirmed round $($boots.Count) on game PID $($game.Id)"
        }
      }
      Start-Sleep -Milliseconds 800
    }
    $trace=Get-Content -Raw -LiteralPath $gameLog
    if($game.HasExited -or $boots.Count -lt 3 -or ([regex]::Matches($trace,'Round started\.')).Count -lt 3 -or
        $trace -match 'Crash!!!|No executable SILEX|Game thread sync interrupted|MissingMethodException'){
      throw 'Round transition regression'
    }
    'PASS: three started rounds and fresh telemetry on one uninterrupted game process.'
    return
  }
  if(!$ExistingGamePid -and [version]$pluginVersion -ge [version]'0.9.5'){
    $trace=Get-Content -Encoding utf8 -LiteralPath $gameLog -Raw
    if($trace -match 'incorrect ID pattern|Game thread sync interrupted' -or !$trace.Contains('Plugin ID: com.cnkd.station') -or !$trace.Contains('Server listening on port')){
      throw 'Game plugin ID, sync or server startup check failed'
    }
    if($PanelDirect){
      if(!$trace.Contains('Direct heartbeat confirmed.')){Start-Sleep -Seconds 1}
      if(!(Select-String -LiteralPath $gameLog -SimpleMatch 'Direct heartbeat confirmed.')){throw 'Missing direct acknowledgment'}
      'PASS: fixed game startup without Station.Node, native plugin ID and direct policy acknowledgment.'
      if($PanelDirect -and [version]$pluginVersion -ge [version]'0.9.11'){
        Wait-Check { Select-String -LiteralPath $gameLog -SimpleMatch '[Station] admins.ini 身份与头衔已上报。' -Quiet -Encoding utf8 } 'No native inventory acknowledgment from center' 15
        'PASS: native inventory acknowledged in the real panel runtime.'
      }
    }else{
    $status=Get-Content -Encoding utf8 -LiteralPath (Join-Path $run 'status.log') -Raw
    if(!$status.Contains("插件 v$pluginVersion 已连接") -or $status -notmatch '游戏已就绪|游戏回合进行中' -or !$status.Contains('中心已连接')){throw 'Console status missing'}
    'PASS: plugin ID, listening port and actual node console state.'
    }
  }
  $headers=@{Authorization="Bearer $owner"}
  function Get-Roster {
    $state=Invoke-RestMethod -Uri $liveUrl -Headers $headers -TimeoutSec 2
    if(!$state.snapshot.current){throw 'The game snapshot is stale'}
    ConvertFrom-Json -InputObject ([string]$state.snapshot.roster)
  }
  function Assert-TestSession {
    $roster=@(Get-Roster)
    if($roster.Count -ne 1 -or $roster[0].Identity -ne "$ExpectedUid@classified" -or
        $roster[0].Session -ne $ExpectedSession.ToString('D')){
      throw 'Expected the specified isolated local test session only.'
    }
    return $roster[0]
  }
  if($ExistingGamePid){
    $player=Assert-TestSession
    if($player.Protected){throw 'Test client must be unprivileged'}
  }elseif(@(Get-Roster).Count){throw 'Expected an empty local server'}
  $body=@{kind='broadcast';requestId=[guid]::NewGuid().ToString();message='Station internal smoke';reason='Isolated runtime verification'}|ConvertTo-Json -Compress
  $command=Invoke-RestMethod -Uri $liveUrl -Headers $headers -Method Post -ContentType 'application/json' -Body $body
  $script:result=$null
  Wait-Check {
    $current=Invoke-RestMethod -Uri $liveUrl -Headers $headers -TimeoutSec 2
    $script:result=$current.commands|Where-Object id -EQ $command.id|Select-Object -First 1
    $script:result.status -in @('invoked','panel_unavailable','failed')
  } 'The real game did not return a broadcast receipt'
  "REAL BROADCAST: "+$script:result.status
  if($script:result.status -ne 'invoked'){throw 'Real broadcast call did not succeed'}
  if([version]$pluginVersion -ge [version]'0.9.1'){
    $readyBy=[DateTime]::UtcNow.AddSeconds(10)
    do{
      $response=Invoke-RestMethod -Uri $liveUrl -Headers $headers -TimeoutSec 2
      $locations=ConvertFrom-Json -InputObject ([string]$response.snapshot.locations)
      $landmarks=@($locations | Where-Object {$_.Id -and $_.Name})
      if($landmarks.Count){break}
      Start-Sleep -Milliseconds 500
    }while([DateTime]::UtcNow -lt $readyBy)
    $landmarks | Select-Object -First 8 | ForEach-Object { "REAL LOCATION: "+$_.Name }
    "REAL MAP LANDMARKS: "+$landmarks.Count
  }
  if($PanelDirect){
    if($landmarks.Count -lt 1){throw 'No map positions through direct mode'}
    if([version]$pluginVersion -ge [version]'0.9.12'){
      Wait-Check {
        $state=Invoke-RestMethod -Uri "$base/api/servers/$uuid/identity" -Headers $headers -TimeoutSec 2
        $null -ne $state.settings.native_seen
      } 'The real panel plugin did not reserve native group IDs'
      'PASS: direct game reported native group IDs.'
    }
    'PASS: game-only launch, native broadcast receipt and real map locations.'
    return
  }
  Wait-Check {
    $state=Invoke-RestMethod -Uri "$base/api/servers/$uuid/identity" -Headers $headers -TimeoutSec 2
    $null -ne $state.settings.native_seen
  } 'The real node did not inventory native group IDs'
  if([Reflection.AssemblyName]::GetAssemblyName($nodeExe).Version -ge [version]'5.17.1.0'){
    $backupDir=Join-Path $env:STATION_CACHE_DIR (([guid]$uuid).ToString('N')+'/native-backups')
    Wait-Check {
      @(Get-ChildItem -LiteralPath $backupDir -Filter '*.dpapi').Count -eq 1 -and
        (Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $run 'status.log')).Contains('原生管理数据已扫描')
    } 'Native inventory did not reach the center or encrypted backup is missing' 38
    $backup=Get-ChildItem -LiteralPath $backupDir -Filter '*.dpapi' | Select-Object -First 1
    $plain=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($backup.FullName),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    $reader=[IO.BinaryReader]::new([IO.MemoryStream]::new($plain))
    try{
      foreach($name in 'admins.ini','bans.ini'){
        $file=Join-Path $root $name
        $size=$reader.ReadInt32()
        if(!(Test-Path -LiteralPath $file)){if($size -ne -1){throw 'Incorrect missing file flag'};continue}
        $expected=[IO.File]::ReadAllBytes($file)
        if($expected.Length -ne $size -or ![Linq.Enumerable]::SequenceEqual[byte]($reader.ReadBytes($size),$expected)){throw 'Native backup differs from original'}
      }
      if($reader.BaseStream.Position -ne $reader.BaseStream.Length){throw 'Unexpected backup data'}
    }finally{$reader.Dispose();[Array]::Clear($plain,0,$plain.Length)}
    'PASS: encrypted native backup matches game root files and sanitized scan reached the center.'
  }
  $createTitle=@{action='member.save';uid='33333333';groupId=$null;reason='Real policy smoke';title=@(@{text='Test';color='#33FFFF'})}|ConvertTo-Json -Compress -Depth 4
  $null=Invoke-RestMethod -Uri "$base/api/servers/$uuid/identity" -Headers $headers -Method Post -ContentType 'application/json' -Body $createTitle
  Wait-Check {
    $cache=Get-Content -Raw -LiteralPath (Join-Path $root 'StationBridge/policy.txt')
    $snapshot=Get-Content -Raw -LiteralPath (Join-Path $root 'StationBridge/receipt.txt')
    $cache.Contains("Q`tstation-identity-v1`t") -and $snapshot.Contains(($cache -split "`n")[0])
  } 'The real Classified plugin could not decode the identity frame'
  'PASS: real Classified plugin decoded the identity policy and resumed its game-thread receipt.'
  if($ExistingGamePid){
    function Invoke-Identity($body){
      $null=Assert-TestSession
      Invoke-RestMethod -Uri "$base/api/servers/$uuid/identity" -Headers $headers -Method Post -ContentType 'application/json' -Body ($body|ConvertTo-Json -Compress -Depth 5)
    }
    $uid=($player.Identity -split '@')[0]
    $playerEventsUrl="$base/api/servers/$uuid/events?player=$uid"
    Wait-Check {
      $events=Invoke-RestMethod -Uri $playerEventsUrl -Headers $headers -TimeoutSec 2
      @($events.rows | Where-Object {$_.kind -eq 'join' -and $_.player -eq $player.Identity}).Count -ge 1
    } 'The native client join was missing from its UID timeline'
    'PASS: the native client join reached the player timeline.'
    $null=Assert-TestSession
    $warningExpiry=[DateTime]::UtcNow.AddHours(1)
    $warningBody=@{player=$uid;kind='warning';requestId=[guid]::NewGuid().ToString();original='Station local warning check';expires=$warningExpiry.ToString('O')}|ConvertTo-Json -Compress
    $null=Invoke-RestMethod -Uri "$base/api/servers/$uuid/penalties" -Headers $headers -Method Post -ContentType 'application/json' -Body $warningBody
    Wait-Check {
      $state=Invoke-RestMethod -Uri $liveUrl -Headers $headers -TimeoutSec 2
      @($state.commands | Where-Object {$_.kind -eq 'warning' -and $_.target -eq $player.Identity -and $_.status -eq 'invoked'}).Count -eq 1
    } 'The real client did not receive a native warning invocation'
    'PASS: the real game invoked the native warning for the connected client.'
    $group=(Invoke-Identity @{action='group.create';name='Local Group A';panelAccess=$true;reservedSlot=$true;rights=@('teleport');title=@()}).result
    $other=(Invoke-Identity @{action='group.create';name='Local Group B';panelAccess=$false;reservedSlot=$true;rights=@();title=@()}).result
    $title=@(@{text='Station Test';color='#33FFFF'})
    $assignment=(Invoke-Identity @{action='member.save';uid=$uid;groupId=$group.id;title=$title}).result
    Wait-Check {@(Get-Roster | Where-Object {$_.Identity -eq $player.Identity -and $_.Protected}).Count -eq 1} 'Native admin access did not reach the connected client session'
    'PASS: the selected local client received native admin state from its center group without reconnecting.'
    $assignment=(Invoke-Identity @{action='member.save';uid=$uid;groupId=$other.id;title=$title;revision=$assignment.revision}).result
    Wait-Check {@(Get-Roster | Where-Object {$_.Identity -eq $player.Identity -and !$_.Protected}).Count -eq 1} 'Switching to reserved-only group did not remove native admin access'
    $assignment=(Invoke-Identity @{action='member.save';uid=$uid;groupId=$group.id;title=$title;revision=$assignment.revision}).result
    Wait-Check {@(Get-Roster | Where-Object {$_.Identity -eq $player.Identity -and $_.Protected}).Count -eq 1} 'Reassignment did not restore native admin access'
    $null=Invoke-Identity @{action='group.delete';groupId=$group.id;revision=$group.revision}
    Wait-Check {@(Get-Roster | Where-Object {$_.Identity -eq $player.Identity -and !$_.Protected}).Count -eq 1} 'Deleted group retained native rights'
    $snapshot=Invoke-RestMethod -Uri "$base/api/servers/$uuid/identity" -Headers $headers -TimeoutSec 2
    $member=$snapshot.members|Where-Object uid -EQ $uid
    if($member.group_id -or $member.panel_access -or $member.effective_title -notmatch 'Station Test'){throw 'Deleting the group did not preserve the independent personal title'}
    'PASS: group switch and deletion revoked native admin access in-game, and the center retained the personal title.'
    if([version]$pluginVersion -ge [version]'0.9.4'){
      Wait-Check {
        $changes=Invoke-RestMethod -Uri ($playerEventsUrl+'&kind=admin') -Headers $headers -TimeoutSec 2
        $changes.rows.Count -ge 4 -and ($changes.rows[0..3].state -join ',') -eq 'off,on,off,on'
      } 'Native permission changes were missing from the player timeline'
      'PASS: native admin protection transitions arrived in the correct UID timeline.'
    }
    $point=@($landmarks | Where-Object Name -Match 'SCP-914' | Select-Object -First 1)
    if($point.Count -eq 0){$point=@($landmarks | Select-Object -First 1)}
    if($point.Count -eq 0){throw 'The actual game supplied no map locations'}
    $teleport=@{kind='teleport_point';requestId=[guid]::NewGuid().ToString();session=$player.Session;point=$point[0].Id}|ConvertTo-Json -Compress
    $move=Invoke-RestMethod -Uri $liveUrl -Headers $headers -Method Post -ContentType 'application/json' -Body $teleport
    Wait-Check {
      $state=Invoke-RestMethod -Uri $liveUrl -Headers $headers -TimeoutSec 2
      ($state.commands|Where-Object id -EQ $move.id|Select-Object -First 1).status -eq 'invoked'
    } 'Native teleport did not execute on the connected client'
    'PASS: a selected map point was delivered to and executed by the real game for the connected client.'
    $kick=@{kind='kick';requestId=[guid]::NewGuid().ToString();session=$player.Session;message='Station local disconnect check'}|ConvertTo-Json -Compress
    $removed=Invoke-RestMethod -Uri $liveUrl -Headers $headers -Method Post -ContentType 'application/json' -Body $kick
    Wait-Check {
      $state=Invoke-RestMethod -Uri $liveUrl -Headers $headers -TimeoutSec 2
      $state.snapshot.current -and ($state.commands|Where-Object id -EQ $removed.id|Select-Object -First 1).status -eq 'invoked' -and
        @(Get-Roster|Where-Object Session -EQ $player.Session).Count -eq 0
    } 'Native kick did not disconnect the actual client session'
    'PASS: native kick disconnected the selected client session and it left the roster.'
    Wait-Check {
      $events=Invoke-RestMethod -Uri $playerEventsUrl -Headers $headers -TimeoutSec 2
      $latest=@($events.rows | Where-Object {$_.kind -in @('join','leave') -and $_.player -eq $player.Identity})
      $latest.Count -ge 2 -and $latest[0].kind -eq 'leave' -and $latest[1].kind -eq 'join'
    } 'The native client leave was missing from its UID timeline after the kick'
    'PASS: the native client leave appeared above its join in the player timeline.'
    return
  }
  $apps[2].Kill();$apps[2].WaitForExit()
  $apps[0].Kill();$apps[0].WaitForExit()
  $bridge=Join-Path $root 'StationBridge'
  $digest=(Get-Content -LiteralPath (Join-Path $bridge 'policy.txt') -TotalCount 1).Trim()
  $offlineBoot=[guid]::NewGuid().ToString()
  $timestamp=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
  $gameEvent="station-live-v1`t1`t$timestamp`t0`nE`t1`t$timestamp`tjoin`t999001`t-`n"
  $encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($gameEvent))
  $path=Join-Path $bridge 'receipt.txt'
  [IO.File]::WriteAllText($path,"$offlineBoot $digest 1 1 $encoded`nstation-file-end`n")
  $spool=Join-Path $env:STATION_CACHE_DIR (([guid]$uuid).ToString('N')+'/game-events')
  Wait-Check { @(Get-ChildItem -LiteralPath $spool -Filter '*.event').Count -eq 1 } 'Offline event did not reach node disk'
  $apps[1].Kill();$apps[1].WaitForExit()
  $apps+=Start-Process -FilePath $nodeExe -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $run 'node-restart.log')
  $apps+=Start-Process -FilePath $Dotnet -ArgumentList @('Station.Center.dll','--urls',$base) -WorkingDirectory $center -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $run 'center-restart.log')
  Wait-Check {
    $result=Invoke-RestMethod -Uri "$base/api/servers/$uuid/events?player=999001%40classified" -Headers $headers -TimeoutSec 2
    @($result.rows).Count -eq 1 -and $result.rows[0].boot -eq $offlineBoot
  } 'Event was not delivered after the node and center restarted'
  'PASS: event received while center offline, retained on disk through node restart, and ingested after reconnect.'
}catch{
  if(Test-Path -LiteralPath $gameLog){Select-String -LiteralPath $gameLog -Pattern '\[Station\]|UnresolvedExternal|NotSupportedException|MissingMethod|TypeLoadException|InvalidProgramException|executable SILEX' | select -Last 18 |% Line}
  if(Test-Path -LiteralPath (Join-Path $run 'node.log')){Get-Content (Join-Path $run 'node.log') -Tail 12}
  throw
}finally{
 foreach($app in $apps){if(!$app.HasExited){$app.Kill();$app.WaitForExit()}}
 if($createdDirect){Remove-Item -LiteralPath $directFile}
}


