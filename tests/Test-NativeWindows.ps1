# SPDX-FileCopyrightText: 2027 CNKD
# SPDX-License-Identifier: Apache-2.0
param([string]$Root=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path,[string]$Output)
$ErrorActionPreference='Stop'
$windows=(Resolve-Path "$PSScriptRoot/../src/Station.Workbench.Windows").Path
if(!$Output){$Output=Join-Path $Root ('work/check-wpf-'+[guid]::NewGuid().ToString('N'))}
$null=New-Item -ItemType Directory -Force -Path $Output
& node.exe "$windows/native-model.mjs" "$Output/generated"
if($LASTEXITCODE){throw 'Native catalogue generation failed'}
$fw='C:/Windows/Microsoft.NET/Framework64/v4.0.30319'
$refs=@('mscorlib','System','System.Core','System.Net.Http','System.Security','System.Web.Extensions','System.Xaml','System.Xml','WPF/WindowsBase','WPF/PresentationCore','WPF/PresentationFramework')|ForEach-Object {"/reference:$fw/$_.dll"}
& "$Root/work/sdk/dotnet.exe" "$Root/work/sdk/sdk/10.0.404/Roslyn/bincore/csc.dll" /nologo /nostdlib /platform:x64 /target:exe /main:NativeScreens /codepage:65001 $refs "/out:$Output/Check.exe" "$windows/Workbench.cs" "$windows/LocalClient.cs" "$windows/V.cs" "$Output/generated/NativeDesk.cs" "$PSScriptRoot/NativeWindows.cs"
if($LASTEXITCODE){throw 'WPF test build failed'}
& "$Output/Check.exe" "$Output"
if($LASTEXITCODE){throw 'Native check failed'}
