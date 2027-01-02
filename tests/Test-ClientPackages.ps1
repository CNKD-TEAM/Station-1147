# SPDX-FileCopyrightText: 2027 CNKD
# SPDX-License-Identifier: Apache-2.0
# Neither native client needs embedded web content.
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$release=Get-Content -LiteralPath (Join-Path $PSScriptRoot '../src/Station.Center/ClientReleases.cs') -Raw -Encoding utf8
if($release -notmatch 'const string Tag = "(D\.\d+\.\d+(?:\.\d+)?)"'){throw 'No release tag'}
$tag=$Matches[1]
$exe=(Resolve-Path -LiteralPath (Join-Path $Output "Station-1147-$tag-Windows.exe")).Path
if($release -notmatch 'const string AndroidTag = "(D\.\d+\.\d+\.\d+)"'){throw 'No Android release tag'}
$androidTag=$Matches[1]
$apk=(Resolve-Path -LiteralPath (Join-Path $Output "Station-1147-$androidTag-Android.apk")).Path
$assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
if($assembly.GetName().Version.ToString(3) -ne $tag.Substring(2)){throw 'Windows version mismatch'}
if($assembly.GetManifestResourceNames() | Where-Object {$_ -match 'web/|WebView|\.(html|js|css)$'}){throw 'Embedded web resource found'}
if($assembly.GetReferencedAssemblies() | Where-Object {$_.Name -like '*WebView*'}){throw 'Unexpected embedded browser dependency'}
if($assembly.EntryPoint.DeclaringType.Name -ne 'Workbench'){throw 'Unexpected launcher'}
$zip=[IO.Compression.ZipFile]::OpenRead($apk)
try{
    if(!$zip.GetEntry('AndroidManifest.xml') -or !$zip.GetEntry('classes.dex')){throw 'Missing Android application'}
    if($zip.Entries | Where-Object {$_.FullName -match '^assets/|\.(html|js|css)$'}){throw 'Unexpected web content'}
    if(@($zip.Entries | Where-Object {$_.FullName -like 'res/drawable/nav_*.xml'}).Count -ne 32){throw 'Native icon catalogue is incomplete'}
}finally{$zip.Dispose()}
& node.exe "$PSScriptRoot/android-native.mjs" $apk
if($LASTEXITCODE){throw 'Android native contract failed'}
Write-Output "PASS native releases $tag / $androidTag"
