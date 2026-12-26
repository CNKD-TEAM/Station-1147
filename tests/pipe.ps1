# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory=$true)][string]$ServerId,[Parameter(Mandatory=$true)][string]$Center,[Parameter(Mandatory=$true)][string]$Player,[string]$LiveBoot,[string]$LiveSession)
$ErrorActionPreference='Stop'
$env:PSModulePath=Join-Path $PSHOME "Modules"
Import-Module -Name (Join-Path $PSHOME "Modules/Microsoft.PowerShell.Security/Microsoft.PowerShell.Security.psd1")
$root=Split-Path $PSScriptRoot
$cache=Join-Path ([IO.Path]::GetTempPath()) ("StationPipeTest-"+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $cache|Out-Null
$certs=@()
try {
  foreach($side in @('node','game')){
    $certs+=New-SelfSignedCertificate -Type Custom -Subject ("CN=Station-Test-"+$side) -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddDays(1) -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.1,1.3.6.1.5.5.7.3.2')
  }
  function Fingerprint($cert){
    $sha=[Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-','') } finally { $sha.Dispose() }
  }
  $env:STATION_SERVER_ID=$ServerId
  $env:STATION_CENTER=$Center
  $env:STATION_GAME_SID=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  $env:STATION_CERT=$certs[0].Thumbprint
  $env:STATION_PEER_SHA256=Fingerprint $certs[1]
  $env:STATION_CACHE_DIR=$cache
  $node=Start-Process -FilePath (Join-Path $root 'bin/Station.Node.exe') -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $cache 'node.log')
  Add-Type -Path (Join-Path $root 'src/Station.Local/Transport.cs')
  $env:STATION_CERT=$certs[1].Thumbprint
  $env:STATION_PEER_SHA256=Fingerprint $certs[0]
  $name="Station."+([guid]$ServerId).ToString('N')
  $payload=''
  for($i=0;$i -lt 8;$i++){
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.',$name,[IO.Pipes.PipeDirection]::InOut)
    try{
      $pipe.Connect(3000)
      $method=[Station.Local.Transport].GetMethod('Verify')
      $verify=[Delegate]::CreateDelegate([Net.Security.RemoteCertificateValidationCallback],$method)
      $tls=[Net.Security.SslStream]::new($pipe,$false,$verify)
      $list=[Security.Cryptography.X509Certificates.X509CertificateCollection]::new()
      $null=$list.Add($certs[1])
      $tls.AuthenticateAsClient('station-node',$list,[Security.Authentication.SslProtocols]::Tls12,$false)
      $payload=[Station.Local.Transport]::Receive($tls)
      if($payload.Contains([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Player)))){
        $bootId=if($LiveBoot){$LiveBoot}else{[guid]::NewGuid().ToString()}
        $receipt=$bootId+' '+[Station.Local.Transport]::Digest($payload)
        if($LiveBoot){
          $label=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('Pipe player'))
          $timestamp=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
          $live="station-live-v1`t1`t$timestamp`nP`t12345`t$LiveSession`t0`t$label`nE`t1`t$timestamp`tjoin`t12345`t-`n"
          $receipt+='  '+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($live))
        }
        [Station.Local.Transport]::Send($tls,$receipt)
        if($LiveBoot -and [Station.Local.Transport]::Receive($tls) -ne "station-live-ack"){throw "节点未返回中心入库确认"}
        Start-Sleep -Milliseconds 450
        break
      }
    }finally{if($tls){$tls.Dispose()};$pipe.Dispose()}
    Start-Sleep -Milliseconds 600
  }
  if(!$payload.StartsWith("station-policy-v1`n") -or !$payload.Contains([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Player)))){throw '未收到测试服实际封禁策略'}
  Write-Output 'PASS: center -> real node executable -> mutually authenticated named pipe -> local policy reader'
}finally{
  if($node -and !$node.HasExited){$node.Kill();$node.WaitForExit()}
  foreach($cert in $certs){Remove-Item -LiteralPath ("Cert:\CurrentUser\My\"+$cert.Thumbprint) -DeleteKey}
  $expectedRoot=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
  if((Split-Path -Parent ([IO.Path]::GetFullPath($cache))) -eq $expectedRoot -and (Split-Path -Leaf $cache) -match '^StationPipeTest-[0-9a-f]{32}$'){
    Remove-Item -LiteralPath $cache -Recurse -Force
  }
}







