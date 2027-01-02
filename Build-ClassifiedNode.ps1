# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param(
    [string]$Destination,
    [string]$ToolDirectory=(Join-Path $PSScriptRoot 'work')
)
$ErrorActionPreference='Stop'
$work=(Get-Item -LiteralPath $ToolDirectory).FullName
if(!$Destination){$Destination=Join-Path $work ('station-node-'+[guid]::NewGuid().ToString('N'))}
$dest=(New-Item -ItemType Directory -Path $Destination).FullName
$dotnet=Join-Path $work 'sdk/dotnet.exe'
$csc=Join-Path $work 'sdk/sdk/10.0.404/Roslyn/bincore/csc.dll'
& "$PSScriptRoot/Build-VoicePlugin.ps1" -Destination "$dest/market/voice" -ToolDirectory $work
$voice="/resource:$dest/market/voice/Station.Voice.Classified.dll,Station.Voice.Classified.dll"
$fw='C:/Windows/Microsoft.NET/Framework64/v4.0.30319'
$refs=@('mscorlib','System','System.Core','System.Web.Extensions','System.ServiceProcess','System.Xml','System.Security','System.Management')|ForEach-Object {"/reference:$fw/$_.dll"}
$src=Get-ChildItem "$PSScriptRoot/src/Station.Node/*.cs","$PSScriptRoot/src/Station.Local/*.cs" | ForEach-Object {$_.FullName}
& $dotnet $csc /nologo /nostdlib /target:exe /optimize+ /codepage:65001 /deterministic+ $refs $voice "/out:$dest/Station.Node.exe" $src
if($LASTEXITCODE){throw 'node build failed'}
$refs=@('Assembly-CSharp','UnityEngine.CoreModule','UnityEngine.JSONSerializeModule','UnityEngine.PhysicsModule','UnityEngine.UnityWebRequestModule','Mirror','SILEX.PluginAPI')|ForEach-Object {"/reference:$work/api/$_.dll"}
$src=Get-ChildItem "$PSScriptRoot/src/Station.Game.Classified/*.cs" | ForEach-Object {$_.FullName}
& $dotnet $csc /nologo /nostdlib /target:library /optimize+ /codepage:65001 /deterministic+ @(Get-ChildItem "$work/d510-netstandard/ref/netstandard2.1/*.dll" | ForEach-Object {"/reference:"+$_.FullName}) $refs $voice "/out:$dest/Station.Game.Classified.dll" $src "$PSScriptRoot/src/Station.Local/MarketFiles.cs"
if($LASTEXITCODE){throw 'plugin build failed'}
Get-ChildItem -LiteralPath $dest | Select-Object FullName,Length,@{Name='Version';Expression={$_.VersionInfo.FileVersion}}
