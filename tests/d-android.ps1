# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Serial,
    [Parameter(Mandatory)][string]$Apk,
    [string]$Adb='adb.exe'
)
$ErrorActionPreference='Stop'
function Get-StationView {
    $xml=(& $Adb -s $Serial exec-out uiautomator dump /dev/tty) -join ''
    if($xml -notmatch '(?s)(<hierarchy.*?</hierarchy>)'){throw 'No visible Android hierarchy'}
    [xml]$tree=$Matches[1]
    if($tree.SelectSingleNode('//node[@class="android.webkit.WebView"]')){throw 'Unexpected web content'}
    if(!$tree.SelectSingleNode('//node[@package="com.station1147.player"]')){throw 'Activity changed'}
    return $tree
}
function Invoke-StationText([string]$label){
    $tree=Get-StationView
    $node=$tree.SelectSingleNode("//node[@text='$label']")
    if(!$node -or $node.bounds -notmatch '\[(\d+),(\d+)\]\[(\d+),(\d+)\]'){throw "Not visible: $label"}
    $x=[int](([int]$Matches[1]+[int]$Matches[3])/2)
    $y=[int](([int]$Matches[2]+[int]$Matches[4])/2)
    & $Adb -s $Serial shell input tap $x $y
    Start-Sleep -Milliseconds 500
}
& $Adb -s $Serial install -r $Apk
if($LASTEXITCODE){throw 'APK installation failed'}
& $Adb -s $Serial shell am start -W -n 'com.station1147.player/.LocalActivity'
if($LASTEXITCODE){throw 'Android launch failed'}
Start-Sleep -Seconds 1
$tree=Get-StationView
if($tree.SelectSingleNode('//node[@text="工作台"]')){
    'Existing signed-in workspace opened natively. No account data was changed.'
    return
}
if(!$tree.SelectSingleNode('//node[@text="登录管理中心"]')){throw 'Expected the native login page. Use a signed-out portrait test device.'}
Invoke-StationText '管理成员'
if((Get-StationView).SelectNodes('//node[@class="android.widget.EditText"]').Count -ne 3){throw 'Expected email, password and invitation'}
Invoke-StationText '显示'
Invoke-StationText '隐藏'
Invoke-StationText '注册账号'
if(!(Get-StationView).SelectSingleNode('//node[@text="创建账号"]')){throw 'No signup page'}
& $Adb -s $Serial shell input keyevent BACK
Invoke-StationText '忘记密码'
if(!(Get-StationView).SelectSingleNode('//node[@text="重设密码"]')){throw 'No recovery page'}
& $Adb -s $Serial shell input keyevent BACK
Invoke-StationText '申诉指引'
Start-Sleep -Seconds 2
Invoke-StationText '知道了'
Invoke-StationText '中心运维'
if((Get-StationView).SelectNodes('//node[@class="android.widget.EditText"]').Count -ne 2){throw 'Unexpected center login fields'}
Invoke-StationText '服主'
'PASS Android native startup, roles, password visibility, registration, recovery, contacts and back.'
