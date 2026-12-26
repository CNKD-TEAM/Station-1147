# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Serial,
    [string]$Adb='adb',
    [string]$ExpectedCenter,
    [string]$Apk,
    [switch]$ManagementOnly
)
$ErrorActionPreference='Stop'
$package=Split-Path $PSScriptRoot
if(!$Apk){
    $file=if($ManagementOnly){'bin/Station.Admin-D.apk'}else{'bin/Station.Mobile-D.apk'}
    $Apk=Join-Path $package $file
}
& $Adb -s $Serial install -r $apk
if($LASTEXITCODE){throw 'APK installation failed'}
& $Adb -s $Serial shell am start -W -n 'com.station1147.player/.PlayerActivity'
if($LASTEXITCODE){throw 'Android workbench launch failed'}
& $Adb -s $Serial shell uiautomator dump /sdcard/StationDWorkbench.xml
$xmlText=(& $Adb -s $Serial shell cat /sdcard/StationDWorkbench.xml | Out-String)
[xml]$document=$xmlText
$nodes=@($document.SelectNodes('//node[@package="com.station1147.player"]'))
$buttons=@($nodes|Where-Object { $_.class -eq 'android.widget.Button' })
$address=@($nodes|Where-Object {$_.class -eq 'android.widget.EditText'})
if($ManagementOnly){
    if($buttons.Count -ne 1 -or $buttons[0].text -cne '连接管理中心' -or $address.Count -ne 1){
        throw 'Android management-only startup layout was not found.'
    }
}elseif($buttons.Count -ne 2 -or $address.Count -ne 1){
    throw 'Android workbench does not display the address input and two role entry buttons.'
}
if($ExpectedCenter -and $address[0].text -cne $ExpectedCenter){
    throw "Expected center address '$ExpectedCenter', found '$($address[0].text)'."
}
if($ManagementOnly){'PASS: Android APK installed and started with only the management-center entry.'}
else{'PASS: D Android APK installed and started with player and administrator buttons.'}
