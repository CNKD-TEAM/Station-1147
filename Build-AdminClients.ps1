# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param(
    [string]$Root=$PSScriptRoot,
    [string]$SigningStore,
    [string]$SigningPasswordFile,
    [switch]$WindowsOnly,
    [string]$SigningAlias='station-local-test'
)
# Run from this checkout with the local .NET, Android build tools and a JDK on PATH.
if(!$SigningStore){ $SigningStore=Join-Path $Root 'work/player-test.p12' }
if(!$SigningPasswordFile){ $SigningPasswordFile=Join-Path $Root 'work/player-test.pass' }
Push-Location -LiteralPath $Root
try {
    $ErrorActionPreference='Stop'
    $fw='C:/Windows/Microsoft.NET/Framework64/v4.0.30319'
    New-Item -ItemType Directory -Path 'outputs' -Force | Out-Null
    $cs='src/Station.Workbench.Windows/Workbench.cs'
    $refs=@('mscorlib','System','System.Core','System.Net.Http','System.Security','System.Web.Extensions','System.Xaml','System.Xml','WPF/WindowsBase','WPF/PresentationCore','WPF/PresentationFramework')|ForEach-Object {"/reference:$fw/$_.dll"}
    & ./work/sdk/dotnet.exe work/sdk/sdk/10.0.404/Roslyn/bincore/csc.dll /nologo /nostdlib /platform:x64 /target:winexe /optimize+ /codepage:65001 /deterministic+ $refs /out:outputs/Station-1147-D.6.3-Windows.exe $cs
    if($LASTEXITCODE){throw 'Windows build failed'}
    Get-Item outputs/Station-1147-D.6.3-Windows.exe | Select-Object Name,Length
    if($WindowsOnly){return}
    $base=(Get-Location).Path
    $src="$base/src/Station.Player.Android"
    $a="$base/work/android-tools/android-15"
    $android="$base/work/android-platform/android-35/android.jar"
    $out="$base/outputs/Station-1147-D.6.3-Android.apk"
    $temp=(New-Item -ItemType Directory -Path ('work/d62-android-'+[guid]::NewGuid().ToString('N'))).FullName
    New-Item -ItemType Directory -Path "$temp/classes","$temp/dex" | Out-Null
    & javac.exe -encoding UTF-8 --release 8 -classpath $android -d "$temp/classes" "$src/PlayerActivity.java"
    if($LASTEXITCODE){throw 'Java failed'}
    $classes=(Get-ChildItem -LiteralPath "$temp/classes" -File -Recurse -Filter '*.class').FullName
    & java.exe -cp "$a/lib/d8.jar" com.android.tools.r8.D8 --release --min-api 26 --lib $android --output "$temp/dex" $classes
    if($LASTEXITCODE){throw 'DEX failed'}
    & "$a/aapt.exe" package -f -M "$src/AndroidManifest.xml" -I $android -F "$temp/unsigned.apk" "$temp/dex"
    if($LASTEXITCODE){throw 'Packaging failed'}
    & "$a/zipalign.exe" -f 4 "$temp/unsigned.apk" "$temp/aligned.apk"
    if($LASTEXITCODE){throw 'Alignment failed'}
    & java.exe -jar "$a/lib/apksigner.jar" sign --ks $SigningStore --ks-key-alias $SigningAlias --ks-pass "file:$SigningPasswordFile" --v4-signing-enabled false --out $out "$temp/aligned.apk"
    if($LASTEXITCODE){throw 'APK signing failed'}
    & java.exe -jar "$a/lib/apksigner.jar" verify --verbose --print-certs $out | Select-Object -First 10
    if($LASTEXITCODE){throw 'APK signature check failed'}
    & "$a/aapt.exe" dump badging $out | Select-Object -First 7
    tar.exe -tf $out | Select-Object -First 8
} finally {
    Pop-Location
}
