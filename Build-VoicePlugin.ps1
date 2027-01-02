# SPDX-FileCopyrightText: 2027 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory)][string]$Destination,[string]$ToolDirectory=(Join-Path $PSScriptRoot 'work'))
$ErrorActionPreference='Stop'
$work=(Get-Item -LiteralPath $ToolDirectory).FullName
$dest=(New-Item -ItemType Directory -Force -Path $Destination).FullName
$refs=@('Assembly-CSharp','UnityEngine.CoreModule','UnityEngine.AudioModule','UnityEngine.UnityWebRequestModule','Mirror','SILEX.PluginAPI')|ForEach-Object {"/reference:$work/api/$_.dll"}
$dll="$dest/Station.Voice.Classified.dll"
& "$work/sdk/dotnet.exe" "$work/sdk/sdk/10.0.404/Roslyn/bincore/csc.dll" /nologo /nostdlib /target:library /optimize+ /codepage:65001 /deterministic+ @(Get-ChildItem "$work/d510-netstandard/ref/netstandard2.1/*.dll"|ForEach-Object {"/reference:"+$_.FullName}) $refs "/out:$dll" "$PSScriptRoot/src/Station.Voice.Classified/VoicePlugin.cs"
if($LASTEXITCODE){throw 'Voice build failed'}
$source="$PSScriptRoot/src/Station.Voice.Classified/market"
$manifest=Get-Content -Raw -Encoding utf8 "$source/plugin.json" | ConvertFrom-Json
if(!$manifest.permissions -or !$manifest.id -or $manifest.server -ne 'Station.Voice.Classified.dll'){ throw 'Plugin metadata or permissions missing' }
foreach($platform in 'android','windows','web'){
    $ui=Get-Content -Raw -Encoding utf8 "$source/$platform.json"|ConvertFrom-Json
    if($ui.platform -ne $platform -or $ui.version -ne $manifest.version -or $ui.plugin -ne $manifest.id -or !$ui.blocks){throw "Invalid $platform UI"}
    foreach($block in $ui.blocks){if(!$block.title -or $block.permission -notin $manifest.permissions.id){throw "Unknown grant in $platform UI"}}
    Copy-Item -LiteralPath "$source/$platform.json" -Destination $dest -Force
}
Copy-Item -LiteralPath "$source/plugin.json" -Destination $dest -Force
[IO.File]::WriteAllText("$dest/sha256.txt",(Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash,[Text.Encoding]::ASCII)
