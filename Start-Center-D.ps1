# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Config,
    [ValidateSet('run','migrate','provision','node-key','reviewer','platform-admin','workspace-admin','workspace-import')][string]$Command='run',
    [string[]]$CommandArguments=@()
)
$ErrorActionPreference='Stop'
$cfgPath=(Get-Item -LiteralPath $Config).FullName
$base=Split-Path -Parent $cfgPath
$settings=[IO.File]::ReadAllText($cfgPath)|ConvertFrom-Json
function Resolve-DeploymentFile([string]$path){
    if([string]::IsNullOrWhiteSpace($path)){throw 'The deployment configuration is missing a file path.'}
    if(![IO.Path]::IsPathRooted($path)){$path=Join-Path $base $path}
    (Get-Item -LiteralPath $path).FullName
}
$cacheVars=@('STATION_DB','ASPNETCORE_Kestrel__Certificates__Default__Path','ASPNETCORE_Kestrel__Certificates__Default__Password')
$saved=@{}
foreach($key in $cacheVars){$saved[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}
$center=Join-Path $PSScriptRoot 'bin/center'
try{
    $env:STATION_DB=[IO.File]::ReadAllText((Resolve-DeploymentFile $settings.DatabaseConnectionFile)).Trim()
    if(!$env:STATION_DB){throw 'The database connection file is empty.'}
    Push-Location -LiteralPath $center
    try{
        if($Command -eq 'run'){
            $address=$null
            if(![Uri]::TryCreate([string]$settings.PublicUrl,[UriKind]::Absolute,[ref]$address) -or
                $address.Scheme -ne 'https' -or $address.AbsolutePath -ne '/' -or
                $address.UserInfo -or $address.Query -or $address.Fragment){throw 'PublicUrl must be an HTTPS origin.'}
            $env:ASPNETCORE_Kestrel__Certificates__Default__Path=Resolve-DeploymentFile $settings.TlsPfx
            $env:ASPNETCORE_Kestrel__Certificates__Default__Password=[IO.File]::ReadAllText((Resolve-DeploymentFile $settings.TlsPasswordFile)).TrimEnd([char]13,[char]10)
            & dotnet .\Station.Center.dll --urls ("https://0.0.0.0:"+$address.Port)
        }else{
            & dotnet .\Station.Center.dll $Command @CommandArguments
        }
        $exitCode=$LASTEXITCODE
    }finally{Pop-Location}
}finally{
    foreach($key in $cacheVars){[Environment]::SetEnvironmentVariable($key,$saved[$key],'Process')}
}
exit $exitCode
