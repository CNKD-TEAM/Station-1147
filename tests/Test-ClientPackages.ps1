# SPDX-FileCopyrightText: 2027 CNKD
# SPDX-License-Identifier: Apache-2.0
# Windows embeds the signed-off web resources. Android contains DEX and native resources.
param([Parameter(Mandatory)][string]$Assets,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$manifestPath=Join-Path $Assets 'client-manifest.json'
$release=Get-Content -LiteralPath (Join-Path $PSScriptRoot '../src/Station.Center/ClientReleases.cs') -Raw -Encoding utf8
if($release -notmatch 'const string Tag = "(D\.\d+\.\d+(?:\.\d+)?)"'){throw 'No release tag'}
$tag=$Matches[1]
$exe=(Resolve-Path -LiteralPath (Join-Path $Output "Station-1147-$tag-Windows.exe")).Path
if($release -notmatch 'const string AndroidTag = "(D\.\d+\.\d+\.\d+)"'){throw 'No Android release tag'}
$androidTag=$Matches[1]
$apk=(Resolve-Path -LiteralPath (Join-Path $Output "Station-1147-$androidTag-Android.apk")).Path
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
    if($win.Count -ne $items.Count){throw 'Unexpected Windows resource count'}
    if($android.Count -ne 0 -or !$zip.GetEntry("classes.dex") -or !$zip.GetEntry("AndroidManifest.xml")){throw 'Expected a native-only APK without a web bundle'}
    foreach($item in $items){
        $name=$item.path
        Test-StationResource $assembly.GetManifestResourceStream("web/$name") $item.sha256 "EXE $name"
    }
    Write-Output "PASS Windows $tag ($($items.Count) embedded files), Android $androidTag (native APK)"
}finally{$zip.Dispose()}
