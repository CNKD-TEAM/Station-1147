# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
param([string]$Center='work/d632/center')
$ErrorActionPreference='Stop'
if($env:STATION_DB -notmatch '^Host=127\.0\.0\.1;'){throw 'Use a disposable local database'}
Add-Type -Path "$Center/Npgsql.dll"
$c=[Npgsql.NpgsqlConnection]::new($env:STATION_DB)
$c.Open()
$tx=$c.BeginTransaction()
function Invoke-TestSql($sql){
    $cmd=$c.CreateCommand()
    $cmd.CommandText=$sql
    $cmd.CommandTimeout=5
    try {$cmd.ExecuteScalar()} finally {$cmd.Dispose()}
}
try{
    $id=[guid]::NewGuid()
    $boot=[guid]::NewGuid()
    $session=[guid]::NewGuid()
    $path="$PSScriptRoot/../src/Station.Center"
    $rank=[regex]::Match((Get-Content "$path/Community.cs" -Raw),'(?s)WITH scope AS .*?ORDER BY seconds DESC,uid').Value.Replace('@p0',"'$id'::uuid").Replace('@p1','7')
    $sample=[regex]::Match((Get-Content "$path/LiveManagement.cs" -Raw),'(?s)WITH samples AS MATERIALIZED .*?ON CONFLICT DO NOTHING').Value.Replace('@p0',"'$id'::uuid")
    Invoke-TestSql @"
    INSERT INTO station_server(id,name,game_kind) VALUES('$id','test','classified');
    INSERT INTO station_staff_hours VALUES('$id','1@classified','A');
    INSERT INTO station_live(server_id,boot,tick,seen,roster) VALUES('$id','$boot',1,now()-interval '50 seconds','[{"Session":"$session","Identity":"1@classified"}]');
    INSERT INTO station_game_event(server_id,boot,ordinal,at,kind,player) VALUES
    ('$id','$boot',1,now()-interval '4 hours','join','1@classified'),
    ('$id','$boot',2,now()-interval '2 hours','zone','1@classified'),
    ('$id',gen_random_uuid(),3,now()-interval '10 minutes','leave','1@classified');
"@
    function Test-Rank($expected){
        $actual=Invoke-TestSql "SELECT seconds FROM ($rank) results"
        if($actual -ne $expected){throw "expected $expected, got $actual"}
    }
    Test-Rank 7200
    Invoke-TestSql $sample
    foreach($n in 45,40,40,10,5){
        Invoke-TestSql "UPDATE station_live SET seen=now()-make_interval(secs=>$n) WHERE server_id='$id';$sample"
    }
    Test-Rank 7215
    Invoke-TestSql "INSERT INTO station_game_event(server_id,boot,ordinal,at,kind,player) VALUES('$id','$boot',4,now()-interval '50 seconds','join','1@classified'),('$id','$boot',5,now()-interval '5 seconds','team','1@classified')"
    Test-Rank 7215
    Invoke-TestSql "INSERT INTO station_game_event(server_id,boot,ordinal,at,kind,player) VALUES('$id','$boot',3,now()-interval '1 hour','leave','1@classified')"
    Test-Rank 10815
    $b,$space,$actor,$branch=1..4|ForEach-Object {[guid]::NewGuid()}
    Invoke-TestSql @"
    INSERT INTO station_server(id,name,game_kind) VALUES('$b','secondary','classified');
    INSERT INTO station_account(id,name,token_hash) VALUES('$actor','Owner','$actor');
    INSERT INTO station_workspace VALUES('$space','$actor','Test','$space');
    INSERT INTO station_workspace_server VALUES('$id','$space'),('$b','$space');
    INSERT INTO station_branch(id,workspace_id,name,leader,features) VALUES('$branch','$space','Group','$id','{hours}');
    INSERT INTO station_branch_member VALUES('$space','$branch','$id'),('$space','$branch','$b');
    INSERT INTO station_presence VALUES('$b',gen_random_uuid(),gen_random_uuid(),'1@classified',now()-interval '2 hours',now()-interval '30 minutes');
"@
    Test-Rank 12615
    $rank=$rank.Replace($id.ToString(),$b.ToString())
    Test-Rank 12615
    'Passed missing leave, other boot, duplicate sample, gap, confirmed leave and cross-server overlap'
}finally{$tx.Rollback();$c.Dispose()}
