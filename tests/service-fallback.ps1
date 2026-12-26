# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
# Exercise the actual automatic setup functions against in-memory service state.
$ErrorActionPreference='Stop'
$source=Get-Content "$PSScriptRoot/../src/Station.Center/ServiceSetup.ps1" -Raw -Encoding UTF8
$scriptBody=$source.Substring($source.IndexOf('function Install-StationInstanceService'))
if(!$scriptBody.StartsWith('function Install-StationInstanceService')){throw 'Registration function missing'}
$name='StationNode_fixture'
$id='fixture'
$account='NT SERVICE\StationNode_fixture'
$cmd='fixture'
$root='fixture'
function Test-StationSystemAccess {return $case -ne 'permissions'}
function Get-CimInstance {param($ClassName,$Filter) return $script:live}
function Invoke-CimMethod {
    param($ClassName,$MethodName,$Arguments,$InputObject)
    if($MethodName -eq 'Delete'){
        if($null -eq $script:live){throw 'unexpected delete'}
        if($case -eq 'cleanup'){return @{ReturnValue=5}}
        $script:live=$null
        $script:deletes++
        return @{ReturnValue=0}
    }
    if($script:live){throw 'service overwritten'}
    $script:tried+=$Arguments.StartName
    if($case -eq 'both' -or ($case -eq 'create' -and $Arguments.StartName -eq 'LocalSystem')){return @{ReturnValue=5}}
    $script:live=@{StartName=$Arguments.StartName;State='Stopped';StartMode='Manual';PathName=$cmd}
    return @{ReturnValue=0}
}
function Get-Acl {param($LiteralPath)
    $acl=[pscustomobject]@{}
    Add-Member -InputObject $acl -MemberType ScriptMethod -Name AddAccessRule -Value {param($r)}
    return $acl
}
function Set-Acl {param($LiteralPath,$AclObject) $script:aclWrites++}
function Start-Service {param($Name)
    if($case -in 'start','cleanup' -and $script:live.StartName -eq 'LocalSystem'){throw 'fixture failure'}
    $script:live.State='Running'
}
function Stop-Service {param($Name) $script:live.State='Stopped'}
function Get-Service {param($Name)
    $mock=[pscustomobject]@{}
    Add-Member -InputObject $mock -MemberType ScriptMethod -Name WaitForStatus -Value {param($s,$t)}
    Add-Member -InputObject $mock -MemberType ScriptMethod -Name Dispose -Value {}
    return $mock
}
function Set-Service {param($Name,$StartupType)
    if($StartupType -ne 'Automatic'){throw 'startup type'}
    $script:live.StartMode='Auto'
}
foreach($case in 'system','permissions','create','start','both','cleanup'){
    $script:live=$null;$script:tried=@();$script:deletes=0;$script:aclWrites=0
    $failed=$false
    try{$output=& ([scriptblock]::Create($scriptBody))}catch{
        $failed=$true
        if($case -notin 'both','cleanup'){throw}
    }
    $expected=switch($case){'system'{'LocalSystem'} 'cleanup'{'LocalSystem'} 'permissions'{$account} default{"LocalSystem,$account"}}
    if(($script:tried -join ',') -ne $expected -or $failed -ne ($case -in 'both','cleanup')){throw "Wrong result for $case"}
    if($case -eq 'start' -and $script:deletes -ne 1){throw 'rollback'}
    if(!$failed -and ($script:live.StartMode -ne 'Auto' -or $script:live.State -ne 'Running' -or $script:aclWrites -ne [int]($case -ne 'system'))){throw 'startup or ACL'}
    Write-Output "PASS mocked Windows service $case"
}