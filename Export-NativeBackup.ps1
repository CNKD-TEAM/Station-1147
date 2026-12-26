# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Backup,[Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Security
$source=Get-Item -LiteralPath $Backup
if($source.Length -gt 9MB -or $source.Extension -ne '.dpapi'){throw 'Invalid native backup.'}
$target=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $target){throw 'Choose a new directory. Existing files cannot be overwritten.'}
$plain=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($source.FullName),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
$reader=[IO.BinaryReader]::new([IO.MemoryStream]::new($plain))
try{
    $items=@{}
    foreach($name in 'admins.ini','bans.ini'){
        $size=$reader.ReadInt32()
        if($size -eq -1){continue}
        if($size -lt 0 -or $size -gt 4MB){throw 'Invalid file length.'}
        $items[$name]=$reader.ReadBytes($size)
        if($items[$name].Length -ne $size){throw 'Incomplete backup.'}
    }
    if($reader.BaseStream.Position -ne $plain.Length){throw 'Unexpected trailing bytes.'}
    $null=New-Item -ItemType Directory -Path $target
    foreach($name in $items.Keys){
        $out=[IO.File]::Open([IO.Path]::Combine($target,$name),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$out.Write($items[$name],0,$items[$name].Length)}finally{$out.Dispose()}
    }
    Write-Output 'Exported to a new directory. Keep this plaintext copy private.'
}finally{
    $reader.Dispose()
    [Array]::Clear($plain,0,$plain.Length)
}
