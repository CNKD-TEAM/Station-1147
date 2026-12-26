#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory=$true)][string]$Directory,[switch]$Initialize,[switch]$Node)
$ErrorActionPreference='Stop'
if(!$IsWindows){throw 'Use the Windows offline signing account'}
$keyRoot=Join-Path $env:LOCALAPPDATA 'Station1147/Signing'
$key=Join-Path $keyRoot 'release.dpapi'
$certPath=Join-Path $keyRoot 'release.cer'
$dir=(Get-Item -LiteralPath $Directory).FullName
$component=if($Node){'station-node'}else{'classified'}
$expected=if($Node){'Station.Node'}else{'Station.Game.Classified'}
$dll=Join-Path $dir $(if($Node){'Station.Node.exe'}else{'Station.Game.Classified.dll'})
$name=[Reflection.AssemblyName]::GetAssemblyName($dll)
if($name.Name -cne $expected -or $name.Version.Revision -ne 0){throw 'Unexpected release component'}
$rsa=[Security.Cryptography.RSA]::Create(3072)
try{
    if($Initialize){
        if((Test-Path $key) -or (Test-Path $certPath)){throw 'A signing identity already exists. Omit -Initialize.'}
        $null=New-Item -ItemType Directory -Path $keyRoot -Force
        $req=[Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Station1147 Offline Plugin Releases',$rsa,'SHA256',[Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $cert=$req.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1),[DateTimeOffset]::UtcNow.AddYears(5))
        [IO.File]::WriteAllBytes($key,[Security.Cryptography.ProtectedData]::Protect($rsa.ExportPkcs8PrivateKey(),$null,'CurrentUser'))
        [IO.File]::WriteAllBytes($certPath,$cert.RawData)
        $cert.Dispose()
    }else{
        $used=0
        $rsa.ImportPkcs8PrivateKey([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($key),$null,'CurrentUser'),[ref]$used)
    }
    $digest=(Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
    $length=(Get-Item -LiteralPath $dll).Length
    if($length -gt 1MB){throw 'Plugin too large'}
    $msg=@('station-release-v1',$component,$name.Version.ToString(3),$digest,"$length",'') -join [char]10
    $signature=$rsa.SignData([Text.Encoding]::ASCII.GetBytes($msg),'SHA256',[Security.Cryptography.RSASignaturePadding]::Pkcs1)
    [IO.File]::WriteAllText("$dll.sig",[Convert]::ToBase64String($signature))
    Copy-Item -LiteralPath $certPath -Destination (Join-Path $dir 'release.cer') -Force
}finally{$rsa.Dispose()}
