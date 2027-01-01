# SPDX-FileCopyrightText: 2027 CNKD
# SPDX-License-Identifier: Apache-2.0
# Check freshly built Windows/Android packages against the same local bundle.
param([Parameter(Mandatory)][string]$Assets,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$manifestPath=Join-Path $Assets 'client-manifest.json'
$release=Get-Content -LiteralPath (Join-Path $PSScriptRoot '../src/Station.Center/ClientReleases.cs') -Raw -Encoding utf8
if($release -notmatch 'const string Tag = "(D\.\d+\.\d+(?:\.\d+)?)"'){throw 'No release tag'}
$tag=$Matches[1]
$exe=(Resolve-Path -LiteralPath (Join-Path $Output "Station-1147-$tag-Windows.exe")).Path
$apk=(Resolve-Path -LiteralPath (Join-Path $Output "Station-1147-$tag-Android.apk")).Path
$manifest=Get-Content -LiteralPath $manifestPath -Raw -Encoding utf8|ConvertFrom-Json
$assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
$zip=[IO.Compression.ZipFile]::OpenRead($apk)
function Test-StationResource($stream,$expected,$label){
    if(!$stream){throw "Missing resource $label"}
    try{
        if((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $expected){throw "Content mismatch $label"}
    }finally{$stream.Dispose()}
}
try{
    $items=@($manifest.files)+@([pscustomobject]@{path='client-manifest.json';sha256=(Get-FileHash $manifestPath).Hash})
    $win=@($assembly.GetManifestResourceNames()|Where-Object { $_.StartsWith('web/') })
    $android=@($zip.Entries|Where-Object {$_.FullName.StartsWith('assets/') -and $_.Name})
    if($win.Count -ne $items.Count -or $android.Count -ne $items.Count){throw 'Unexpected resource count'}
    foreach($item in $items){
        $name=$item.path
        Test-StationResource $assembly.GetManifestResourceStream("web/$name") $item.sha256 "EXE $name"
        $entry=$zip.GetEntry("assets/$name")
        if(!$entry){throw "Missing APK resource $name"}
        Test-StationResource $entry.Open() $item.sha256 "APK $name"
    }
    Write-Output "PASS $tag : $($items.Count) identical packaged files per platform including manifest"
}finally{$zip.Dispose()}
