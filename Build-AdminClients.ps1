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
if($Assets){$Assets=(Resolve-Path -LiteralPath $Assets).Path}
$outputPath=(New-Item -Type Directory -Force -Path $Output).FullName
$temp=(New-Item -Type Directory -Path (Join-Path $Root ('work/client-'+[guid]::NewGuid().ToString('N')))).FullName
if(!$AndroidOnly){
    if(!$Assets){
        $Assets="$temp/assets"
        Push-Location "$PSScriptRoot/src/Station.Web"
        try{ & npm.cmd run build:client -- $Assets; if($LASTEXITCODE){throw 'Web build failed'} }finally{Pop-Location}
    }
    & node.exe "$PSScriptRoot/tests/client-assets.mjs" $Assets
    if($LASTEXITCODE){throw 'Web resources do not match'}
    $fw='C:/Windows/Microsoft.NET/Framework64/v4.0.30319'
    $wv="$Root/work/webview2"
    $windows="$PSScriptRoot/src/Station.Workbench.Windows"
    $refs=@('mscorlib','System','System.Core','System.Net.Http','System.Security','System.Web.Extensions','System.Xaml','System.Xml','WPF/WindowsBase','WPF/PresentationCore','WPF/PresentationFramework')|ForEach-Object {"/reference:$fw/$_.dll"}
    $flags=@()
    foreach($name in 'Microsoft.Web.WebView2.Core','Microsoft.Web.WebView2.Wpf'){
        $flags+="/reference:$wv/lib/net462/$name.dll"
        $flags+="/resource:$wv/lib/net462/$name.dll,$name.dll"
    }
    $flags+="/resource:$wv/runtimes/win-x64/native/WebView2Loader.dll,WebView2Loader.dll"
    $flags+="/resource:$wv/LICENSE.txt,WebView2-LICENSE.txt"
    $flags+="/resource:$wv/NOTICE.txt,WebView2-NOTICE.txt"
    foreach($item in Get-ChildItem -LiteralPath $Assets -Recurse -File){
        $assetName=$item.FullName.Substring($Assets.TrimEnd('\','/').Length+1).Replace('\','/')
        $flags+="/resource:$($item.FullName),web/$assetName"
    }
    $exe="$outputPath/Station-1147-D.6.4.4-Windows.exe"
    & "$Root/work/sdk/dotnet.exe" "$Root/work/sdk/sdk/10.0.404/Roslyn/bincore/csc.dll" /nologo /nostdlib /platform:x64 /target:winexe /optimize+ /codepage:65001 /deterministic+ $refs $flags "/win32icon:$windows/CNKD.ico" "/out:$exe" "$windows/Workbench.cs" "$windows/LocalClient.cs"
    if($LASTEXITCODE){throw 'Windows build failed'}
    Get-Item -LiteralPath $exe|Select-Object Name,Length
    if($WindowsOnly){return}
}
$src="$PSScriptRoot/src/Station.Player.Android"
$a="$Root/work/android-tools/android-15"
$android="$Root/work/android-platform/android-35/android.jar"
$out="$outputPath/Station-1147-D.6.5.1-Android.apk"
New-Item -ItemType Directory -Path "$temp/classes","$temp/dex"|Out-Null
$sources=(Get-ChildItem -LiteralPath $src -File -Filter '*.java').FullName
& javac.exe -encoding UTF-8 --release 8 -classpath $android -d "$temp/classes" $sources
if($LASTEXITCODE){throw 'Java failed'}
$classes=(Get-ChildItem -LiteralPath "$temp/classes" -File -Recurse -Filter '*.class').FullName
& java.exe -cp "$a/lib/d8.jar" com.android.tools.r8.D8 --release --min-api 26 --lib $android --output "$temp/dex" $classes
if($LASTEXITCODE){throw 'DEX failed'}
& "$a/aapt.exe" package -f -M "$src/AndroidManifest.xml" -S "$src/res" -I $android -F "$temp/unsigned.apk" "$temp/dex"
if($LASTEXITCODE){throw 'Packaging failed'}
& "$a/zipalign.exe" -f 4 "$temp/unsigned.apk" "$temp/aligned.apk"
if($LASTEXITCODE){throw 'Alignment failed'}
& java.exe -jar "$a/lib/apksigner.jar" sign --ks $SigningStore --ks-key-alias $SigningAlias --ks-pass "file:$SigningPasswordFile" --v4-signing-enabled false --out $out "$temp/aligned.apk"
if($LASTEXITCODE){throw 'APK signing failed'}
& java.exe -jar "$a/lib/apksigner.jar" verify --verbose --print-certs $out
if($LASTEXITCODE){throw 'APK signature check failed'}
if(!$AndroidOnly){
    & "$PSScriptRoot/tests/Test-ClientPackages.ps1" -Assets $Assets -Output $outputPath
}
Get-Item -LiteralPath $out|Select-Object Name,Length
