# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory=$true)][string]$Dotnet,[Parameter(Mandatory=$true)][string]$Scratch)
$ErrorActionPreference='Stop'
$env:PSModulePath=Join-Path $PSHOME 'Modules'
Import-Module -Name (Join-Path $PSHOME 'Modules/Microsoft.PowerShell.Security/Microsoft.PowerShell.Security.psd1')
if(!$env:STATION_DB){throw 'Run against a disposable database'}
$root=Split-Path $PSScriptRoot
$center=if($env:STATION_TEST_CENTER){$env:STATION_TEST_CENTER}else{Join-Path $root 'bin/center'}
$exe=Join-Path $center 'Station.Center.dll'
$uuid=[guid]::NewGuid().ToString()
$tmp=(New-Item -ItemType Directory (Join-Path $Scratch "d-https-$uuid")).FullName
$web=$null
$cert=$null
$trust=$null
try{
 & $Dotnet $exe migrate
 if($LASTEXITCODE){throw 'Migration failed'}
 $env:STATION_ADMIN_TEST=(& $Dotnet $exe provision $uuid 'D internal test' 'D-admin' owner classified|Select-Object -Last 1).Trim()
 $env:STATION_PLATFORM_TEST=(& $Dotnet $exe platform-admin 'D-platform-test'|Select-Object -Last 1).Trim()
 $env:STATION_PLAYER_UID=(Get-Random -Minimum 100000000 -Maximum 999999999).ToString()+'@classified'
 $env:STATION_PLAYER_TEST=(& $Dotnet $exe player $env:STATION_PLAYER_UID|Select-Object -Last 1).Trim()
 $cert=New-SelfSignedCertificate -DnsName 'localhost' -Type SSLServerAuthentication -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 2048 -NotAfter (Get-Date).AddDays(1) -KeyExportPolicy Exportable -FriendlyName "Station-D-HTTPS-$uuid"
 $trust=[Security.Cryptography.X509Certificates.X509Store]::new('Root','CurrentUser')
 $trust.Open([Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
 $public=[Security.Cryptography.X509Certificates.X509Certificate2]::new($cert.RawData)
 $trust.Add($public)
 $password=[Guid]::NewGuid().ToString('N')
 $pfx=Join-Path $tmp 'center.pfx'
 $null=Export-PfxCertificate -Cert $cert -FilePath $pfx -Password (ConvertTo-SecureString $password -AsPlainText -Force)
 $env:ASPNETCORE_Kestrel__Certificates__Default__Path=$pfx
 $env:ASPNETCORE_Kestrel__Certificates__Default__Password=$password
 $base='https://localhost:25160'
 $web=Start-Process -FilePath $Dotnet -ArgumentList @('Station.Center.dll','--urls',$base) -WorkingDirectory $center -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $tmp 'center.log') -RedirectStandardError (Join-Path $tmp 'center.err')
 node (Join-Path $PSScriptRoot 'd-workbench.mjs') (Join-Path $root 'bin/workbench/Station.Workbench.exe') $base (Join-Path $tmp 'webview')
 if($LASTEXITCODE){Get-Content (Join-Path $tmp 'center.err') -Tail 10;throw 'Workbench rehearsal failed'}
}finally{
 if($web -and !$web.HasExited){$web.Kill();$web.WaitForExit()}
 if($trust -and $public){$trust.Remove($public);$public.Dispose()}
 if($trust){$trust.Dispose()}
 if($cert){Remove-Item -LiteralPath ('Cert:\CurrentUser\My\'+$cert.Thumbprint) -DeleteKey}
 if($pfx -and (Test-Path -LiteralPath $pfx)){Remove-Item -LiteralPath $pfx -Force}
 foreach($variable in 'STATION_ADMIN_TEST','STATION_PLATFORM_TEST','STATION_PLAYER_TEST','STATION_PLAYER_UID','ASPNETCORE_Kestrel__Certificates__Default__Path','ASPNETCORE_Kestrel__Certificates__Default__Password'){
   [Environment]::SetEnvironmentVariable($variable,$null,'Process')
 }
}
