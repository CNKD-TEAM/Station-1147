// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Npgsql;
class UpgradeCycle {
    static async Task Main(){
        var db=Environment.GetEnvironmentVariable("STATION_DB");
        if(!db.StartsWith("Host=127.0.0.1;")||!db.Contains("Port=29435;"))throw new Exception("only disposable PG");
        await using var c=new NpgsqlConnection(db); await c.OpenAsync();
        async Task<object> Sql(string q){await using var cmd=new NpgsqlCommand(q,c);return await cmd.ExecuteScalarAsync();}
        var a=Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory,"Station.Center.dll"));
        var conf=new ConfigurationBuilder().AddInMemoryCollection().Build();
        conf["Workspace:DeploymentDirectory"]=Path.GetFullPath("work/d634/signed");
        foreach(string component in new[]{"PluginPolicy","NodeUpdates"}){
            var type=a.GetType(component);type.GetMethod("Load").Invoke(null,new object[]{conf});
            var rel=type.GetProperty("Latest").GetValue(null);
            if(rel==null)throw new Exception("Invalid signature");
        }
        var updates=a.GetType("NodeUpdates");
        var latest=updates.GetProperty("Latest").GetValue(null);
        var digest=latest.GetType().GetProperty("Digest").GetValue(latest);
        var actor=Guid.NewGuid();var id=Guid.NewGuid();var session=Guid.NewGuid().ToString("N");
        var h=new DefaultHttpContext();h.Items["connection"]=c;
        h.Items["workspace"]=Activator.CreateInstance(a.GetType("WorkspacePrincipal"),actor,Guid.Empty,"test@localhost","test","platform",true,false);
        var body=JsonSerializer.SerializeToElement(new {actor,current="5.18.4",version="5.18.5",digest,cycle=true,session,revision=50});
        async Task Run()=>await (Task)a.GetType("Fleet").GetMethod("UpdateNode",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{h,id,body});
        async Task Poll(string version)=>await (Task)updates.GetMethod("Poll").Invoke(null,new object[]{c,id,h,version,true});
        await Sql($"INSERT INTO station_server(id,name,game_kind,process_owner,last_poll,process_reported_at,desired_process,process_status,process_revision,process_ack_revision,node_updater,process_control_v2,node_version,game_session) VALUES('{id}','fixture','classified','managed',now(),now(),'running','running',50,50,true,true,'5.18.4','{session}');INSERT INTO station_live(server_id,boot,tick,seen,roster,game_state) VALUES('{id}',gen_random_uuid(),1,now(),'[1]',jsonb_build_object('round','waiting'))");
        try{await Run();throw new Exception("occupied");}catch(Exception e)when(e.GetType().Name=="Problem"){}
        await Sql($"UPDATE station_live SET roster='[]' WHERE server_id='{id}'");
        await Run();await Poll("5.18.4");
        if(h.Response.Headers.ContainsKey("X-Station-Node-Job"))throw new Exception("stop not confirmed");
        await Sql($"UPDATE station_server SET process_status='stopped',process_ack_revision=process_revision,game_session=NULL WHERE id='{id}'");
        await Poll("5.18.4");
        if(!h.Response.Headers.ContainsKey("X-Station-Node-Job"))throw new Exception("missing job");
        await Poll("5.18.5");
        if((string)await Sql($"SELECT desired_process FROM station_server WHERE id='{id}'")!="running")throw new Exception("not resumed");
        await Sql($"UPDATE station_server SET desired_process='stopped' WHERE id='{id}';UPDATE station_node_upgrade SET status='installing' WHERE server_id='{id}'");
        await Poll("5.18.5");
        if((string)await Sql($"SELECT desired_process FROM station_server WHERE id='{id}'")!="stopped")throw new Exception("overridden stop");
        Console.WriteLine("PASS signatures, occupied rejection, queued stop, confirmed update, resume and intervening stop");
    }
}
