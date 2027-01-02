# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param(
    [string]$Root=$PSScriptRoot,
    [string]$SigningStore,
    [string]$SigningPasswordFile,
    [switch]$WindowsOnly,
    [switch]$AndroidOnly,
    [string]$Assets,
    [string]$SigningAlias='station-local-test',
    [string]$Output
)
$ErrorActionPreference='Stop'
if($WindowsOnly -and $AndroidOnly){throw 'Choose at most one platform switch'}
if(!$SigningStore){$SigningStore=Join-Path $Root 'work/player-test.p12'}
if(!$SigningPasswordFile){$SigningPasswordFile=Join-Path $Root 'work/player-test.pass'}
if(!$Output){$Output=Join-Path $Root 'outputs'}
$outputPath=(New-Item -Type Directory -Force -Path $Output).FullName
$temp=(New-Item -Type Directory -Path (Join-Path $Root ('work/client-'+[guid]::NewGuid().ToString('N')))).FullName
$windows="$PSScriptRoot/src/Station.Workbench.Windows"
& node.exe "$windows/native-model.mjs" "$temp/generated"
if($LASTEXITCODE){throw 'Native catalogue generation failed'}
if(!$AndroidOnly){
    $fw='C:/Windows/Microsoft.NET/Framework64/v4.0.30319'
    $refs=@('mscorlib','System','System.Core','System.Net.Http','System.Security','System.Web.Extensions','System.Xaml','System.Xml','WPF/WindowsBase','WPF/PresentationCore','WPF/PresentationFramework')|ForEach-Object {"/reference:$fw/$_.dll"}
    $exe="$outputPath/Station-1147-D.6.7.0-Windows.exe"
    & "$Root/work/sdk/dotnet.exe" "$Root/work/sdk/sdk/10.0.404/Roslyn/bincore/csc.dll" /nologo /nostdlib /platform:x64 /target:winexe /optimize+ /codepage:65001 /deterministic+ $refs "/win32icon:$windows/CNKD.ico" "/out:$exe" "$windows/Workbench.cs" "$windows/LocalClient.cs" "$windows/V.cs" "$temp/generated/NativeDesk.cs"
    if($LASTEXITCODE){throw 'Windows build failed'}
    Get-Item -LiteralPath $exe|Select-Object Name,Length
    if($WindowsOnly){return}
}
$src="$PSScriptRoot/src/Station.Player.Android"
$a="$Root/work/android-tools/android-15"
$android="$Root/work/android-platform/android-35/android.jar"
$out="$outputPath/Station-1147-D.6.7.0-Android.apk"
New-Item -ItemType Directory -Path "$temp/classes","$temp/dex"|Out-Null
$sources=(Get-ChildItem -LiteralPath $src -File -Filter '*.java').FullName
& javac.exe -encoding UTF-8 --release 8 -classpath $android -d "$temp/classes" $sources
if($LASTEXITCODE){throw 'Java failed'}
$classes=(Get-ChildItem -LiteralPath "$temp/classes" -File -Recurse -Filter '*.class').FullName
& java.exe -cp "$a/lib/d8.jar" com.android.tools.r8.D8 --release --min-api 26 --lib $android --output "$temp/dex" $classes
if($LASTEXITCODE){throw 'DEX failed'}
& "$a/aapt.exe" package -f -M "$src/AndroidManifest.xml" -S "$src/res" -S "$temp/generated/res" --auto-add-overlay -I $android -F "$temp/unsigned.apk" "$temp/dex"
if($LASTEXITCODE){throw 'Packaging failed'}
& "$a/zipalign.exe" -f 4 "$temp/unsigned.apk" "$temp/aligned.apk"
if($LASTEXITCODE){throw 'Alignment failed'}
& java.exe -jar "$a/lib/apksigner.jar" sign --ks $SigningStore --ks-key-alias $SigningAlias --ks-pass "file:$SigningPasswordFile" --v4-signing-enabled false --out $out "$temp/aligned.apk"
if($LASTEXITCODE){throw 'APK signing failed'}
& java.exe -jar "$a/lib/apksigner.jar" verify --verbose --print-certs $out
if($LASTEXITCODE){throw 'APK signature check failed'}
if(!$AndroidOnly){
    & "$PSScriptRoot/tests/Test-ClientPackages.ps1" -Output $outputPath
}
Get-Item -LiteralPath $out|Select-Object Name,Length
