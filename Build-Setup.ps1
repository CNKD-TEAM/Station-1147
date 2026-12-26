# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory)][string]$Center,[switch]$VerifyFirstConnection)
$ErrorActionPreference='Stop'
$centerPath=(Get-Item -LiteralPath $Center).FullName
$work=(Get-Item "$PSScriptRoot/work").FullName
$fw='C:/Windows/Microsoft.NET/Framework64/v4.0.30319'
$refs=@('mscorlib','System','System.Core','System.Web.Extensions','System.IO.Compression','System.Windows.Forms','Microsoft.VisualBasic') | ForEach-Object {"/reference:$fw/$_.dll"}
function Get-DeploymentDigest([string]$name){(Get-FileHash -LiteralPath "$centerPath/node-files/$name").Hash}
$pins=Join-Path $work ('StationSetup-'+[guid]::NewGuid().ToString('N')+'.cs')
@"
static class ReleasePins {
    internal const string Plugin="$(Get-DeploymentDigest 'Station.Game.Classified.dll')";
    internal const string Node="$(Get-DeploymentDigest 'Station.Node.exe')";
    internal const string Certificate="$(Get-DeploymentDigest 'release.cer')";
    internal const string ServiceScript="$((Get-FileHash -LiteralPath "$PSScriptRoot/src/Station.Center/ServiceSetup.ps1").Hash)";
}
"@ | Set-Content -LiteralPath $pins -Encoding utf8
try{
  & "$work/sdk/dotnet.exe" "$work/sdk/sdk/10.0.404/Roslyn/bincore/csc.dll" /nologo /nostdlib /target:exe /optimize+ /codepage:65001 /deterministic+ $refs "/win32manifest:$PSScriptRoot/src/Station.Setup/Setup.manifest" "/out:$centerPath/Station.Setup.exe" "$PSScriptRoot/src/Station.Setup/Setup.cs" $pins
  if($LASTEXITCODE){throw '安装器编译失败'}
  if($VerifyFirstConnection){
    # A separate .NET Framework process must make the first request without
    # inheriting PowerShell's network defaults or using a live owner ticket.
    $check=Join-Path $work ('StationFirstConnection-'+[guid]::NewGuid().ToString('N')+'.exe')
    try{
      & "$work/sdk/dotnet.exe" "$work/sdk/sdk/10.0.404/Roslyn/bincore/csc.dll" /nologo /nostdlib /target:exe /codepage:65001 $refs "/out:$check" "$PSScriptRoot/tests/InstallerFirstConnection.cs"
      if($LASTEXITCODE){throw '安装器首次连接测试编译失败'}
      & $check "$centerPath/Station.Setup.exe"
      if($LASTEXITCODE){throw '未能通过安装器首次连接测试，请勿发布'}
    }finally{if(Test-Path -LiteralPath $check){Remove-Item -LiteralPath $check}}
  }
}finally{Remove-Item -LiteralPath $pins}
