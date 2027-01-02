# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param(
    [Parameter(Mandatory=$true)][string]$Dotnet,
    [Parameter(Mandatory=$true)][string]$Center,
    [Parameter(Mandatory=$true)][string]$Scratch,
    [Parameter(Mandatory=$true)][string]$DeploymentDirectory,
    [string]$Workbench,
    [string]$Screenshots,
    [switch]$Browser,
    [switch]$MockCap,
    [switch]$TestMfa,
    [switch]$TestAdminRecovery
)
$ErrorActionPreference='Stop'
if(!$env:STATION_DB){throw 'Set STATION_DB to an isolated database.'}
$Center=(Resolve-Path -LiteralPath $Center).Path
$dll=Join-Path $Center 'Station.Center.dll'
$tmp=(New-Item -ItemType Directory (Join-Path $Scratch ('workspace-test-'+[guid]::NewGuid()))).FullName
$proc=$null
$cert=$null
$pfx=$null
try{
    & $Dotnet $dll migrate
    if($LASTEXITCODE){throw 'Database migration failed'}
    $cert=New-SelfSignedCertificate -DnsName 'localhost' -Type SSLServerAuthentication -CertStoreLocation Cert:\CurrentUser\My -KeyLength 2048 -NotAfter (Get-Date).AddDays(1) -KeyExportPolicy Exportable
    $secret=[Guid]::NewGuid().ToString('N')
    $pfx=Join-Path $tmp 'workspace.pfx'
    $null=Export-PfxCertificate -Cert $cert -FilePath $pfx -Password (ConvertTo-SecureString $secret -AsPlainText -Force)
    $pem=Join-Path $tmp 'workspace.pem'
    $lines=@('-----BEGIN CERTIFICATE-----',[Convert]::ToBase64String($cert.RawData,[Base64FormattingOptions]::InsertLineBreaks),'-----END CERTIFICATE-----')
    $lines | Set-Content -Encoding ascii -LiteralPath $pem
    $origin='https://localhost:25171'
    $settings=@{
        ASPNETCORE_ENVIRONMENT='Development'
        ASPNETCORE_Kestrel__Certificates__Default__Path=$pfx
        ASPNETCORE_Kestrel__Certificates__Default__Password=$secret
        Workspace__Smtp__Host='127.0.0.1'
        Workspace__Smtp__Port='25172'
        Workspace__Smtp__From='station@example.test'
        Workspace__DeploymentDirectory=(Resolve-Path -LiteralPath $DeploymentDirectory).Path
        # The installer validates the embedded public address. InstallerCheck exchanges only over loopback.
        Workspace__PublicOrigin=$(if($env:STATION_SETUP_TEST){'https://station.example.org'}else{$origin})
        NODE_EXTRA_CA_CERTS=$pem
    }
    if($env:STATION_TEST_MARKET -eq '1'){
        $settings.Station__PanelKeys=(New-Item -ItemType Directory "$tmp/keyring").FullName
        $sample=(New-Item -ItemType Directory "$tmp/example").FullName
        $settings.STATION_SAMPLE_PATH=$tmp
        Set-Content "$sample/plugin.json" '{"id":"roles","game":"classified","version":"1.0.0","management":false}' -Encoding ascii
        Set-Content "$sample/Role.cs" 'public class Role { }' -Encoding ascii
        Set-Content "$sample/Test.csproj" '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><AssemblyName>Station.Addon.roles</AssemblyName><Version>1.0.0</Version></PropertyGroup></Project>' -Encoding ascii
        Compress-Archive -Path "$sample/*" -DestinationPath "$tmp/roles.zip"
        & $Dotnet build "$sample/Test.csproj" -o "$tmp/compiled" -p:NuGetAudit=false
        if($LASTEXITCODE){throw 'Example plugin build failed'}
        $views=(New-Item -ItemType Directory "$tmp/ui").FullName
        Set-Content "$views/plugin.json" '{"id":"roles","game":"classified","version":"1.0.1","permissions":[{"id":"view","name":"View"},{"id":"extra","name":"Extra"}]}' -Encoding ascii
        foreach($platform in @('web','windows','android')){
            Set-Content "$views/$platform.json" ('{"plugin":"roles","version":"1.0.1","platform":"'+$platform+'","title":"Guide","schema":1,"blocks":[{"type":"text","title":"User","permission":"view","text":"read"},{"type":"text","title":"Staff","permission":"extra","text":"staff"}]}') -Encoding ascii
        }
        Copy-Item "$sample/Role.cs" "$views/Role.cs"
        Compress-Archive -Path "$views/*" -DestinationPath "$tmp/ui.zip"
        & $Dotnet build "$sample/Test.csproj" -o "$tmp/next" -p:Version=1.0.1 -p:NuGetAudit=false
        if($LASTEXITCODE){throw 'Example UI plugin build failed'}
    }
    if($MockCap){
        $settings.Workspace__Cap__ApiEndpoint='http://127.0.0.1:25174/test/'
        $settings.Workspace__Cap__Secret=[Guid]::NewGuid().ToString('N')
        $settings.Workspace__Cap__Required='true'
    }
    if($TestMfa){
        $key=[byte[]]::new(32)
        $random=[Security.Cryptography.RandomNumberGenerator]::Create()
        try{$random.GetBytes($key)}finally{$random.Dispose()}
        $settings.Workspace__Mfa__EncryptionKey=[Convert]::ToBase64String($key)
        $settings.STATION_TEST_MFA='1'
    }
    if($TestAdminRecovery){$settings.STATION_TEST_ADMIN_RECOVERY='1'}
    if($Browser){$settings.STATION_TEST_BROWSER='1'}
    $previous=@{}
    foreach($key in $settings.Keys){$previous[$key]=[Environment]::GetEnvironmentVariable($key,'Process');[Environment]::SetEnvironmentVariable($key,$settings[$key],'Process')}
    $proc=Start-Process -FilePath $Dotnet -ArgumentList @('Station.Center.dll','--urls',$origin) -WorkingDirectory $Center -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $tmp 'center.log') -RedirectStandardError (Join-Path $tmp 'center.err')
    if($Workbench){
        node (Join-Path $PSScriptRoot 'workspace.mjs') $origin $Dotnet $dll $Workbench (Join-Path $tmp 'webview') $Screenshots
    }else{node (Join-Path $PSScriptRoot 'workspace.mjs') $origin $Dotnet $dll}
    if($LASTEXITCODE){Get-Content (Join-Path $tmp 'center.log') -Tail 25;throw 'Workspace integration failed'}
}finally{
    if($proc -and !$proc.HasExited){$proc.Kill();$proc.WaitForExit()}
    if($cert){Remove-Item -LiteralPath ('Cert:\CurrentUser\My\'+$cert.Thumbprint) -DeleteKey}
    if($pfx -and (Test-Path -LiteralPath $pfx)){Remove-Item -LiteralPath $pfx -Force}
    if($previous){
        foreach($key in $previous.Keys){
            if($null -eq $previous[$key]){Remove-Item -LiteralPath "Env:$key" -ErrorAction SilentlyContinue}
            else{[Environment]::SetEnvironmentVariable($key,$previous[$key],'Process')}
        }
    }
}
