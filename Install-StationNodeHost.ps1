#Requires -RunAsAdministrator
# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Manifest,
    [Parameter(Mandatory=$true)][pscredential]$ServiceAccount,
    [string]$NodeExe
)
$ErrorActionPreference = 'Stop'
if (!$NodeExe) {$NodeExe=Join-Path $PSScriptRoot 'bin/Station.Node.exe'}
$exe=(Get-Item -LiteralPath $NodeExe).FullName
$profileList=(Get-Item -LiteralPath $Manifest).FullName
if ([IO.Path]::GetExtension($exe) -ne '.exe') {throw 'Supply the Station.Node executable'}
& $exe check-host $profileList
if ($LASTEXITCODE -ne 0) {throw 'Host deployment validation failed'}
$name='StationNodeHost'
if (Get-Service -Name $name -ErrorAction SilentlyContinue) {
    throw 'StationNodeHost is already installed. Inspect the existing service before changing it.'
}
$command='"'+$exe+'" service "'+$profileList+'"'
New-Service -Name $name -BinaryPathName $command -DisplayName 'Station 1147 Node Host' -StartupType Automatic -Credential $ServiceAccount | Out-Null
Start-Service -Name $name
Get-Service -Name $name | Select-Object Name,Status,StartType
