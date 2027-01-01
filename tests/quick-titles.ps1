# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param([Parameter(Mandatory=$true)][string]$Center)
$ErrorActionPreference='Stop'
if($env:STATION_DB -notmatch '^Host=127\.0\.0\.1;'){throw 'Use a disposable local database'}
$dir=(Resolve-Path $Center).Path
Add-Type -Path "$dir/Npgsql.dll"
$type=[Reflection.Assembly]::LoadFrom("$dir/Station.Center.dll").GetType('IdentityTitles')
$c=[Npgsql.NpgsqlConnection]::new($env:STATION_DB)
$c.Open()
$tx=$c.BeginTransaction()
function Invoke-FixtureSql([string]$sql){
    $cmd=$c.CreateCommand()
    try{$cmd.CommandText=$sql;return $cmd.ExecuteScalar()}finally{$cmd.Dispose()}
}
function Read-TitleFixture([guid]$id){
    $task=$type.GetMethod('Read').Invoke($null,@($c,$id,'owner','classified',$actor))
    return $task.GetAwaiter().GetResult()
}
function Set-TitleFixture([guid]$id,$payload,$role='owner'){
    $json=[System.Text.Json.JsonDocument]::Parse([string]($payload|ConvertTo-Json -Compress -Depth 10))
    $task=$type.GetMethod('Write').Invoke($null,@($c,$id,$actor,$role,'classified',$json.RootElement,'127.0.0.1'))
    $null=$task.GetAwaiter().GetResult()
}
function Assert-TitleFixture($ok,$message){if(!$ok){throw $message}}
function Assert-TitleRejected([scriptblock]$operation,[string]$expected){
    try{& $operation}catch{if($_.Exception.ToString().Contains($expected)){return};throw}
    throw "Expected rejection: $expected"
}
$a,$b,$foreign,$actor,$space,$branch,$group=1..7|ForEach-Object {[guid]::NewGuid()}
try{
    $null=Invoke-FixtureSql @"
INSERT INTO station_server(id,name,game_kind) VALUES('$a','主服','classified'),('$b','分服','classified'),('$foreign','其他服','classified');
INSERT INTO station_account(id,name,token_hash) VALUES('$actor','Owner','$actor');
INSERT INTO station_workspace VALUES('$space','$actor','Test','$space');
INSERT INTO station_workspace_server VALUES('$a','$space'),('$b','$space');
INSERT INTO station_branch(id,workspace_id,name,leader,features) VALUES('$branch','$space','Group','$a','{admins,native,titles}');
INSERT INTO station_branch_member VALUES('$space','$branch','$a'),('$space','$branch','$b');
INSERT INTO station_native_scan(server_id,credential_revision,stamp,inventory) VALUES('$a',1,'fixture',
'{"groups":[{"number":2,"name":"Game","uids":["123","456"],"panel":true,"reservedSlot":true,"rights":["bankick"],"title":[{"text":"原生","color":"#FFFFFF"}]}]}');
INSERT INTO station_player_name VALUES('$b','123@classified','同空间昵称',now()),('$foreign','123@classified','其他服昵称',now()+interval '1 hour');
INSERT INTO station_identity_config(server_id,native_seen,native_ids) VALUES('$a',now(),'{2}');
INSERT INTO station_identity_number(server_id,number,kind,entry) VALUES('$a',3,'group','$group');
INSERT INTO station_identity_group(server_id,id,number,name,rights,title,panel_access) VALUES('$a','$group',3,'管理','{teleport}','[{"text":"默认"}]',true);
INSERT INTO station_identity_member(server_id,uid,group_id) VALUES('$a',789,'$group');
"@
    $root=Read-TitleFixture $a
    Assert-TitleFixture ($root.nativeTitles[0].nickname -eq '同空间昵称' -and !$root.nativeTitles[1].nickname) 'Nickname scope'
    $set=@{action='title.set';mode='native';uid='123';check=$root.nativeTitles[0].check;title=@(@{text='新头衔';color='#00ff00'})}
    Assert-TitleRejected {Set-TitleFixture $a $set 'manager'} '仅服主'
    Set-TitleFixture $a $set
    Assert-TitleRejected {Set-TitleFixture $a $set} '来源已变化'
    $child=(Read-TitleFixture $b).inherited[0]
    Assert-TitleFixture ($child.effective_title -match '新头衔') 'Main title did not reach child'
    Set-TitleFixture $b @{action='title.remove';mode='inherited';uid='123';check=$child.check}
    $hidden=(Read-TitleFixture $b).inherited[0]
    Assert-TitleFixture ($hidden.effective_title -eq '[]' -and $hidden.panel_access -and $hidden.rights -contains 'bankick') 'Child deletion changed rights'
    Set-TitleFixture $b @{action='title.restore';mode='inherited';uid='123';check=$hidden.check}
    Assert-TitleFixture ((Read-TitleFixture $b).inherited[0].effective_title -match '新头衔') 'Restore child'
    Set-TitleFixture $a @{action='title.remove';mode='native';uid='123';check=(Read-TitleFixture $a).nativeTitles[0].check}
    Assert-TitleFixture ((Invoke-FixtureSql "SELECT count(*) FROM station_game_identity WHERE server_id IN ('$a','$b') AND uid=123 AND title='[]' AND panel_access AND reserved_slot AND rights='{bankick}'") -eq 2) 'Native delete or privileges'
    Set-TitleFixture $a @{action='title.restore';mode='native';uid='123';check=(Read-TitleFixture $a).nativeTitles[0].check}
    Assert-TitleFixture ((Invoke-FixtureSql "SELECT count(*) FROM station_game_identity WHERE server_id IN ('$a','$b') AND uid=123 AND title::text LIKE '%原生%' AND panel_access") -eq 2) 'Native restore'
    Set-TitleFixture $a @{action='title.remove';mode='personal';uid='789';revision=1}
    Assert-TitleFixture ((Read-TitleFixture $a).members[0].effective_title -eq '[]') 'Hide default'
    Set-TitleFixture $a @{action='title.restore';mode='personal';uid='789';revision=2}
    Set-TitleFixture $a @{action='title.set';mode='personal';uid='789';revision=3;title=@(@{text='自定义'})}
    Set-TitleFixture $a @{action='title.remove';mode='group';groupId=$group;revision=1}
    $member=(Read-TitleFixture $a).members[0]
    Assert-TitleFixture ($member.effective_title -match '自定义' -and $member.effective_rights -contains 'teleport') 'Group edit changed personal title or permission'
    $null=Invoke-FixtureSql "INSERT INTO station_identity_member(server_id,uid,group_id) SELECT '$a',uid,'$group' FROM generate_series(5001,5501) AS uid"
    $large=(Read-TitleFixture $a).members
    Assert-TitleFixture ($large.Count -eq 502 -and $large[-1].uid -eq '5501') 'The directory lost members beyond the first 500'
    'PASS: all 502 identity members remain searchable'
    'PASS: scoped player names, native and inherited edit/remove/restore, permissions, revision and owner checks, member/group isolation'
}finally{$tx.Rollback();$c.Dispose()}
