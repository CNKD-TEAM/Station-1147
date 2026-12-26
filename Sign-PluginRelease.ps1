# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param(
  [Parameter(Mandatory=$true)][ValidateSet('classified','scpsl')][string]$Game,
  [Parameter(Mandatory=$true)][string]$Version,
  [Parameter(Mandatory=$true)][string]$Dll,
  [Parameter(Mandatory=$true)][string]$CertificateThumbprint
)
$ErrorActionPreference='Stop'
$parsed=$null
if(![version]::TryParse($Version,[ref]$parsed) -or $parsed.ToString() -cne $Version){throw 'Use a normalized version such as 0.2.1'}
$file=Get-Item -LiteralPath $Dll
$assemblyName=if($Game -eq 'classified'){'Station.Game.Classified'}else{'Station.Game.LabApi'}
if($file.Length -gt 1MB -or [Reflection.AssemblyName]::GetAssemblyName($file.FullName).Name -cne $assemblyName){throw 'DLL assembly name or size does not match the selected game'}
$store=[Security.Cryptography.X509Certificates.X509Store]::new('My','CurrentUser')
try{
  $store.Open([Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
  $certs=$store.Certificates.Find('FindByThumbprint',$CertificateThumbprint,$false)
  if($certs.Count -ne 1){throw 'Signing certificate not found in CurrentUser/My'}
  $rsa=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($certs[0])
  try{
    if(!$rsa -or $rsa.KeySize -lt 2048){throw 'RSA signing key of at least 2048 bits required'}
    $digest=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    $length=$file.Length.ToString([Globalization.CultureInfo]::InvariantCulture)
    $message="station-release-v1`n$Game`n$Version`n$digest`n$length`n"
    $signature=$rsa.SignData([Text.Encoding]::ASCII.GetBytes($message),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
    [Convert]::ToBase64String($signature)
  }finally{if($rsa){$rsa.Dispose()}}
}finally{$store.Dispose()}
