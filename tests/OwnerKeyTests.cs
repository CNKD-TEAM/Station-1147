// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Npgsql;
class OwnerKeyTests {
    static async Task Main(){
        var db=Environment.GetEnvironmentVariable("STATION_DB");
        if(!db.StartsWith("Host=127.0.0.1;")||!db.Contains("Port=29435;"))throw new Exception("only disposable PG");
        await using var ds=NpgsqlDataSource.Create(db);
        await using var c=await ds.OpenConnectionAsync();
        async Task Sql(string q){await using var cmd=new NpgsqlCommand(q,c);await cmd.ExecuteNonQueryAsync();}
        var a=Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory,"Station.Center.dll"));
        var t=a.GetType("WorkspaceAdmin");
        var id=Guid.NewGuid(); var second=Guid.NewGuid();var foreign=Guid.NewGuid();var actor=Guid.NewGuid();var w=Guid.NewGuid();
        var h=new DefaultHttpContext();h.Items["connection"]=c;
        h.Items["workspace"]=Activator.CreateInstance(a.GetType("WorkspacePrincipal"),actor,Guid.Empty,"test@localhost","test","owner",false,false);
        await Sql($@"INSERT INTO station_account(id,name,token_hash) VALUES('{actor}','tester','{actor}');
          INSERT INTO station_workspace_login(id,scope,email,salt,password_hash) VALUES('{actor}','{Guid.Empty}','{actor}@localhost','','');
          INSERT INTO station_workspace VALUES('{w}','{actor}','test','{w}');
          INSERT INTO station_server(id,name,game_kind,last_poll) VALUES('{id}','test','classified',now()),('{second}','test2','classified',now()),('{foreign}','other','classified',now());
          INSERT INTO station_workspace_server(server_id,workspace_id) VALUES('{id}','{w}'),('{second}','{w}');
          INSERT INTO station_staff_hours VALUES('{id}','123@classified','test');
          INSERT INTO station_presence VALUES('{id}',gen_random_uuid(),gen_random_uuid(),'123@classified',now()-interval '3 hours',now()),('{id}',gen_random_uuid(),gen_random_uuid(),'123@classified',now()-interval '2 hours',now());");
        var boot=Guid.NewGuid();
        var text=$"station-live-v1\t1\t{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\t0\t0.9.13\n";
        foreach(var p in new[]{"", "\tcm9vbQ==", "\t\t57", "\t\t6000", "\tcm9vbQ==\t61"})
            text+=$"P\t{Random.Shared.Next(10000,100000)}\t{Guid.NewGuid()}\t0\tVGVzdA=={p}\n";
        await ((Task)a.GetType("LiveManagement").GetMethod("Accept").Invoke(null,new object[]{c,id,boot,text}));
        async Task<JsonElement> Call(string method,int status,params object[] args){
            var result=await (Task<IResult>)t.GetMethod(method,BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);
            if(((IStatusCodeHttpResult)result).StatusCode!=status)throw new Exception(method+" unexpected HTTP "+((IStatusCodeHttpResult)result).StatusCode);
            return JsonSerializer.SerializeToElement((result as IValueHttpResult)?.Value);
        }
        var roster=await Call("LiveRoster",200,h,CancellationToken.None);
        var players=roster.GetProperty("servers")[0].GetProperty("players").EnumerateArray().ToList();
        var samples=players.Where(p=>p.GetProperty("latencyMs").ValueKind==JsonValueKind.Number).Select(p=>p.GetProperty("latencyMs").GetInt32()).Order().ToArray();
        if(players.Count!=5||!samples.SequenceEqual(new[]{57,61}))throw new Exception("Roster mismatch");
        Console.WriteLine("PASS old/new player packets, missing and invalid latency, location");
        Task<JsonElement> Change(string action,Guid? key=null)=>Call("CommunityChange",200,h,JsonSerializer.SerializeToElement(new{action,key}));
        Task<JsonElement> Query(string key,string command,int status=200,Guid? server=null){
            var context=new DefaultHttpContext();context.Request.Headers.Authorization="Bearer "+key;
            return Call("ChatRead",status,context,ds,JsonSerializer.SerializeToElement(new{command,server}));
        }
        var first=await Change("key.create");
        var key=first.GetProperty("key").GetString();
        try{await Change("key.create");throw new Exception("duplicate key");}catch(Exception e)when(e.GetType().Name=="Problem"){}
        if((await Query(key,"servers")).GetProperty("servers").GetArrayLength()!=2)throw new Exception("scope");
        await Query(key,"status",404,foreign);
        await Query(key,"status",200,id);
        await Query(key,"round",200,second);
        var seconds=(await Query(key,"rank",200,id)).GetProperty("rows")[0].GetProperty("seconds").GetInt64();
        if(seconds!=10800)throw new Exception("time "+seconds);
        var reset=await Change("key.reset",first.GetProperty("id").GetGuid());
        await Query(key,"servers",401);
        await Query(reset.GetProperty("key").GetString(),"servers");
        await Change("key.revoke",reset.GetProperty("id").GetGuid());
        await Query(reset.GetProperty("key").GetString(),"servers",401);
        Console.WriteLine("PASS owner multi-server key, scope, 3 hours de-duplicated, reset and revoke");
    }
}
