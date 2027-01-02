# SPDX-FileCopyrightText: 2027 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $Directory).Path
$test=Join-Path ([IO.Path]::GetTempPath()) ('Station-Market-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path "$test/Station","$test/Plugins","$test/SCP Classified Site_Data"
$server=[guid]::NewGuid()
$origin=[Uri]'https://station.example.org'
$voice='Station.Voice.Classified.dll'
$binary=Join-Path $dir "market/voice/$voice"
$expected=(Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash
$assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$dir/Station.Node.exe"))
$type=$assembly.GetType('Station.Local.MarketFiles',$true)
$agent=$type.GetConstructor([type[]]@([string])).Invoke([object[]]@([string]$test))
$state=$agent.Report()|ConvertFrom-Json
if(!$state.writable -or $state.present -or $state.hash -ne $expected){throw 'Agent not ready or release mismatch'}
$job=[guid]::NewGuid()
$other=[guid]::NewGuid()
$marker=Join-Path $test 'Plugins/Other.dll'
[IO.File]::WriteAllText($marker,'fixture')
$body="install|$job|https://station.example.org|$server|"+('A'*64)
$agent.Receive($body.Replace("$server","$other"),$server,$origin)
if(Test-Path "$test/Plugins/$voice"){throw 'Unexpected cross-server write'}
$agent.Receive($body,$server,$origin)
$state=$agent.Report()|ConvertFrom-Json
if(!$state.ok -or $state.receipt -ne "$job" -or !$state.present){throw 'Missing install receipt'}
if((Get-FileHash -LiteralPath "$test/Plugins/$voice" -Algorithm SHA256).Hash -ne $expected){throw 'Wrong DLL'}
if([IO.File]::ReadAllLines("$test/Station/voice.txt")[1] -ne "$server"){throw 'Wrong profile'}
$agent.Receive("uninstall|$job||$server|",$server,$origin)
if(!(Test-Path "$test/Plugins/$voice")){throw 'Duplicate receipt changed the operation'}
$agent.Receive("uninstall|$([guid]::NewGuid())||$server|",$server,$origin)
$state=$agent.Report()|ConvertFrom-Json
if(!$state.ok -or $state.present -or (Test-Path "$test/Station/voice.txt") -or (Test-Path "$test/Plugins/$voice") -or [IO.File]::ReadAllText($marker) -ne 'fixture'){throw 'Removal failed'}
[IO.File]::WriteAllText("$test/Station/voice.txt",'unrelated file')
if(($agent.Report()|ConvertFrom-Json).writable){throw 'Unexpected overwrite allowed'}
'PASS Station.Node included plugin, install, replay, scoped removal and foreign file preservation.'
