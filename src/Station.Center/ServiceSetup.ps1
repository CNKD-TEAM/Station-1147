#Requires -RunAsAdministrator
# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: FSL-1.1-MIT
param([switch]$Remove,[switch]$Automatic)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$profileData=Get-Content -LiteralPath './server.json' -Raw -Encoding UTF8|ConvertFrom-Json
$id=([guid]$profileData.ServerId).ToString('N')
$name='StationNode_'+$id
$exe=(Get-Item -LiteralPath './Station.Node.exe').FullName
$list=(Get-Item -LiteralPath './host.json').FullName
$root=(Get-Item -LiteralPath '..').FullName
$account='NT SERVICE\'+$name
$cmd='"'+$exe+'" service "'+$list+'" '+$name
$service=Get-CimInstance Win32_Service -Filter "Name='$name'"
if($service -and $service.PathName -ne $cmd){throw 'Service name belongs to another installation.'}
if($Remove){
    if(!$service){return}
    if($service.State -ne 'Stopped'){Stop-Service -Name $name}
    if($service.StartName -eq $account){
        $acl=Get-Acl -LiteralPath $root
        $acl.PurgeAccessRules([Security.Principal.NTAccount]$account)
        Set-Acl -LiteralPath $root -AclObject $acl
    }
    & "$env:SystemRoot\System32\sc.exe" delete $name
    exit $LASTEXITCODE
}
if($profileData.Mode -ne 'managed' -or $profileData.GameRoot -ne '..'){throw 'Only for independent game instances.'}
if($service){throw 'Service already installed. Check Windows Services.'}
if(!(Test-Path -LiteralPath "$root\SCP Classified Site.exe" -PathType Leaf) -or
    !(Test-Path -LiteralPath "$root\SCP Classified Site_Data" -PathType Container) -or
    $root -eq [IO.Path]::GetPathRoot($root) -or $root.StartsWith('\\') -or
    $root -in @($env:windir,$env:ProgramFiles,$env:ProgramData,$env:USERPROFILE,[Environment]::GetFolderPath('Desktop'))){
    throw 'Use a dedicated local game folder.'
}
if(!(Test-Path -LiteralPath './secrets/server.token' -PathType Leaf)){throw 'Node credential missing.'}
if(!$Automatic){
    $credential=Get-Credential -Message 'Dedicated service account with Log on as a service and access to this instance.'
    New-Service -Name $name -BinaryPathName $cmd -DisplayName ('Station Node '+$id) -StartupType Automatic -Credential $credential | Out-Null
    Start-Service -Name $name
    return
}
# Never launch system code from a directory another local tenant can replace.
function Test-StationSystemAccess {
    $trusted=@('S-1-5-18','S-1-5-32-544','S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464')
    $admin=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    if($admin -match '-500$'){$trusted+=$admin}
    $write=[Security.AccessControl.FileSystemRights]'Write, Delete, DeleteSubdirectoriesAndFiles, ChangePermissions, TakeOwnership'
    $todo=[Collections.Generic.Stack[IO.FileSystemInfo]]::new()
    $todo.Push([IO.DirectoryInfo]::new($root))
    while($todo.Count){
        $item=$todo.Pop()
        if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked path in game directory.'}
        $security=$item.GetAccessControl()
        if($security.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $trusted){return $false}
        foreach($entry in $security.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){
            if($entry.AccessControlType -eq 'Allow' -and ($entry.FileSystemRights -band $write) -and
               $entry.IdentityReference.Value -notin $trusted){return $false}
        }
        if($item -is [IO.DirectoryInfo]){
            foreach($child in $item.EnumerateFileSystemInfos()){$todo.Push($child)}
        }
    }
    return $true
}

function Install-StationInstanceService([string]$identity){
    $created=$false
    $added=$false
    try{
        $result=Invoke-CimMethod -ClassName Win32_Service -MethodName Create -Arguments @{
            Name=$name;DisplayName="Station Node $id";PathName=$cmd;ServiceType=[uint32]16
            ErrorControl=[uint32]1;StartMode='Manual';DesktopInteract=$false;StartName=$identity
        }
        if($result.ReturnValue -ne 0){throw "Register error $($result.ReturnValue)"}
        $created=$true
        if($identity -eq $account){
            $acl=Get-Acl -LiteralPath $root
            $rule=[Security.AccessControl.FileSystemAccessRule]::new($account,'Modify','ContainerInherit,ObjectInherit','None','Allow')
            $acl.AddAccessRule($rule)
            Set-Acl -LiteralPath $root -AclObject $acl
            $added=$true
        }
        Start-Service -Name $name
        $controller=Get-Service -Name $name
        try{$controller.WaitForStatus('Running',[TimeSpan]::FromSeconds(15))}finally{$controller.Dispose()}
        Set-Service -Name $name -StartupType Automatic
        $live=Get-CimInstance Win32_Service -Filter "Name='$name'"
        if($live.StartMode -ne 'Auto' -or $live.State -ne 'Running' -or $live.StartName -ne $identity){
            throw 'Service state or identity mismatch.'
        }
        Write-Output "Started $identity"
    }catch{
        if($created){
            $failed=Get-CimInstance Win32_Service -Filter "Name='$name'"
            if(!$failed -or $failed.PathName -ne $cmd -or $failed.StartName -ne $identity){throw 'Service changed.'}
            if($failed.State -ne 'Stopped'){Stop-Service -Name $name}
            if($added){
                $acl.RemoveAccessRuleSpecific($rule)
                Set-Acl -LiteralPath $root -AclObject $acl
            }
            $deleted=Invoke-CimMethod -InputObject $failed -MethodName Delete
            if($deleted.ReturnValue -ne 0){throw 'Service cleanup failed.'}
            for($i=0;$i -lt 20 -and (Get-CimInstance Win32_Service -Filter "Name='$name'");$i++){Start-Sleep -Milliseconds 150}
        }
        throw
    }
}

if(Test-StationSystemAccess){
    try{
        Install-StationInstanceService 'LocalSystem'
        return
    }catch{
        if(Get-CimInstance Win32_Service -Filter "Name='$name'"){throw}
        Write-Output 'Fallback:registration'
    }
}else{
    Write-Output 'Fallback:permissions'
}
Install-StationInstanceService $account
