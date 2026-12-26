// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Generic;
using Npgsql;
class PanelCycle {
 static async Task Main(){
    var db=Environment.GetEnvironmentVariable("STATION_DB");
    if(!db.StartsWith("Host=127.0.0.1;")||!db.Contains("Port=29435;"))throw new Exception("only disposable PG");
    await using var ds=NpgsqlDataSource.Create(db);
    await using var c=await ds.OpenConnectionAsync();
    async Task<object> Sql(string q){await using var cmd=ds.CreateCommand(q);return await cmd.ExecuteScalarAsync();}
    var a=Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory,"Station.Center.dll"));
    var conf=new ConfigurationBuilder().AddInMemoryCollection().Build();
    conf["Workspace:DeploymentDirectory"]=Path.GetFullPath("work/d635/game");
    var policy=a.GetType("PluginPolicy");
    policy.GetMethod("Load").Invoke(null,new object[]{conf});
    var digest=JsonSerializer.SerializeToElement(policy.GetProperty("Latest").GetValue(null)).GetProperty("Digest").GetString();
    var services=new ServiceCollection().AddSingleton<IConfiguration>(conf).BuildServiceProvider();
    var actor=Guid.NewGuid();var w=Guid.NewGuid();
    var h=new DefaultHttpContext();h.Items["connection"]=c;h.RequestServices=services;
    h.Items["workspace"]=Activator.CreateInstance(a.GetType("WorkspacePrincipal"),actor,Guid.Empty,"test@localhost","test","owner",false,false);
    await Sql($@"INSERT INTO station_account(id,name,token_hash) VALUES('{actor}','tester','{actor}');
       INSERT INTO station_workspace_login(id,scope,email,salt,password_hash) VALUES('{actor}','{Guid.Empty}','{actor}@localhost','','');
       INSERT INTO station_workspace VALUES('{w}','{actor}','test','{w}');");
    var desk=a.GetType("InstanceDesk");
    var fleet=a.GetType("Fleet");
    var flags=BindingFlags.NonPublic|BindingFlags.Static;
    var listener=new HttpListener();
    var address="http://127.0.0.1:29581/";
    listener.Prefixes.Add(address);listener.Start();
    const string live="/Plugins/Station.Game.Classified.dll";
    foreach(var mode in new[]{"idle","occupied","wrong","corrupt","arrival","stopped","failstart"}){
        var id=Guid.NewGuid();var boot=Guid.NewGuid();
        var prefix="Mcsm:"+id.ToString("N")+":";
        var instance=Guid.NewGuid().ToString("N");
        conf[prefix+"Address"]=address;conf[prefix+"DaemonId"]=Guid.NewGuid().ToString("N");conf[prefix+"InstanceId"]=instance;conf[prefix+"Key"]="test-only";
        bool resume=mode!="stopped";
        int state=resume?3:0;
        var roster=mode=="occupied"?"[{}]":"[]";
        var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("test-token"+id)));
        await Sql($@"INSERT INTO station_server(id,name,game_kind,last_poll,process_owner,deploy_mode) VALUES('{id}','test','classified',now(),'platform','mcsm');
          INSERT INTO station_workspace_server(server_id,workspace_id) VALUES('{id}','{w}');
          INSERT INTO station_node_credential VALUES('{id}','{hash}');
          INSERT INTO station_live(server_id,boot,tick,seen,roster,plugin_version,game_state) VALUES('{id}','{boot}',1,now()-interval '{(resume?0:90)} seconds','{roster}','0.9.12',jsonb_build_object('round','waiting'));");
        var list=await (Task<List<Dictionary<string,object>>>)fleet.GetMethod("Visible",flags).Invoke(null,new object[]{h,id});
        var item=list.Single();
        var stamp=desk.GetMethod("PanelStamp").Invoke(null,new object[]{conf,item});
        var body=JsonSerializer.SerializeToElement(new{actor,boot,revision=item["revision"],credential=item["credential_revision"],panelStamp=stamp,resume,digest,current="0.9.12"});
        async Task Push()=>await (Task)fleet.GetMethod("UpdatePlugin",flags).Invoke(null,new object[]{h,id,body});
        if(mode=="occupied"){
            try{await Push();throw new Exception("players not blocked");}catch(Exception e)when(e.GetType().Name=="Problem"){}
            Console.WriteLine("PASS occupied");continue;
        }
        await Push();
        try{await Push();throw new Exception("duplicate job");}catch(Exception e)when(e.GetType().Name=="Problem"){}
        var table=new Dictionary<string,byte[]>{{live,Encoding.ASCII.GetBytes("MZold")},{live+".previous",Encoding.ASCII.GetBytes("MZlegacy")}};
        string name=""; int stops=0,starts=0;
        var worker=desk.GetNestedType("PanelUpdates");
        var runner=Activator.CreateInstance(worker,ds,conf,services,null);
        var run=(Task)worker.GetMethod("Run",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(runner,new object[]{id,CancellationToken.None});
        while(!run.IsCompleted){
            var request=listener.GetContextAsync();
            if(await Task.WhenAny(request,run)==run)break;
            var x=await request;
            var q=x.Request;
            var url=q.Url.AbsolutePath;
            var paths=q.QueryString;
            using var ms=new MemoryStream();await q.InputStream.CopyToAsync(ms);
            var raw=ms.ToArray();
            object result=true;byte[] bytes=null;
            if(url=="/api/instance")result=new{instanceUuid=instance,started=1,status=state};
            else if(url=="/api/files/")result="url\n"+(mode=="wrong"?Guid.NewGuid():id)+"\ntest-token"+id+"\n";
            else if(url=="/api/files/list"){
                string f=paths["file_name"];
                bool found=table.ContainsKey(paths["target"]+"/"+f);
                result=new{items=found?new[]{new{name=f}}:Array.Empty<object>(),total=found?1:0};
            }else if(url=="/api/files/mkdir"){}
            else if(url=="/api/files/download"||url=="/api/files/upload"){
                name=paths["file_name"]??paths["upload_dir"];result=new{addr=q.Url.Authority,password="mockticket"};
            }else if(url.StartsWith("/download/")){
                bytes=table[name];
            }else if(url.StartsWith("/upload/")){
                string bodyText=Encoding.Latin1.GetString(raw);
                var file=Regex.Match(bodyText,@"station-[0-9a-f]{32}\.pending").Value;
                var content=File.ReadAllBytes("work/d635/game/Station.Game.Classified.dll");
                if(raw.AsSpan().IndexOf(content)<0||file=="")throw new Exception("multipart");
                table[name+file]=mode=="corrupt"?Encoding.ASCII.GetBytes("MZcorrupt"):content;
                if(mode=="arrival")await Sql($"UPDATE station_live SET roster='[1]' WHERE server_id='{id}'");
                bytes=Encoding.ASCII.GetBytes("OK");
            }else if(url=="/api/files/move"){
                var moves=JsonSerializer.Deserialize<JsonElement>(raw).GetProperty("targets")[0];
                var from=moves[0].GetString();var to=moves[1].GetString();
                if((from==live||to==live)&&state!=0)throw new Exception("live swap");
                table.Add(to,table[from]);table.Remove(from);
            }else if(url.EndsWith("/stop")){state=0;stops++;}
            else if(url.EndsWith("/open")){
                starts++;
                if(mode=="failstart"&&starts==1){result=false;state=0;}
                else{
                    state=3;var version=table[live].Length>20?"0.9.14":"0.9.12";
                    await Sql($"UPDATE station_live SET boot=gen_random_uuid(),plugin_version='{version}',seen=now() WHERE server_id='{id}'");
                }
            }else throw new Exception(url);
            bytes??=JsonSerializer.SerializeToUtf8Bytes(new{status=200,data=result});
            x.Response.ContentType="text/plain; charset=utf-8";
            x.Response.ContentLength64=bytes.Length;
            await x.Response.OutputStream.WriteAsync(bytes);
            x.Response.Close();
        }
        await run;
        var phase=(string)await Sql($"SELECT phase FROM station_panel_update WHERE server_id='{id}'");
        string expected=mode=="idle"||mode=="stopped"?"done":mode=="failstart"?"restored":"failed";
        if(phase!=expected||state!=(resume?3:0)||stops!=(mode=="idle"||mode=="failstart"?1:0)||
          (table[live].Length>20)!=(expected=="done")||(phase=="done"&&!table.Keys.Any(k=>k.StartsWith("/Station/Backups/")&&k.EndsWith(".bak"))))
            throw new Exception(mode+" "+phase+" "+await Sql($"SELECT detail FROM station_panel_update WHERE server_id='{id}'"));
        Console.WriteLine("PASS "+mode+" "+phase);
        listener.Stop();listener.Start();
    }
    listener.Close();
 }
}
