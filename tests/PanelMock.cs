// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
class PanelMock {
    static async Task Main(){
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var url=new Uri("http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port);
        const string id="ffeeddccbbaa99887766554433221100";
        var type=Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory,"Station.Center.dll")).GetType("InstanceDesk");
        var parse=type.GetMethod("ParseBinding",BindingFlags.Static|BindingFlags.NonPublic);
        void Check(string address,bool? allow,bool expected){
            foreach(bool discovery in new[]{true,false}){
                var input=JsonSerializer.SerializeToElement(new {address,allowHttp=allow,key="test-only",daemon=id,instance=id});
                try{parse.Invoke(null,new object[]{input,discovery});if(!expected)throw new Exception("unsafe approval");}
                catch(TargetInvocationException e)when(!expected&&e.InnerException.GetType().Name=="Problem"){}
            }
        }
        Check("http://mc.example:23333",null,false);
        Check("http://mc.example:23333",false,false);
        Check("http://mc.example:23333",true,true);
        Check("https://mc.example",false,true);
        Check("http://localhost",true,false);
        Check("http://user@mc.example",true,false);
        Check("http://mc.example/?a=b",true,false);
        Check("ftp://mc.example",true,false);
        Console.WriteLine("PASS: panel discovery and binding require explicit HTTP consent");
        var binding=Activator.CreateInstance(type.GetNestedType("Binding",BindingFlags.NonPublic),url,id,id,"mock",false);
        var panel=type.GetMethod("Panel",BindingFlags.Static|BindingFlags.NonPublic);
        async Task<JsonElement> Call(string action,string stamp=""){
            var body=JsonSerializer.SerializeToElement(new {stamp});
            var t=(Task<object>)panel.Invoke(null,new object[]{binding,action,body,"",0,null,null});
            return JsonSerializer.SerializeToElement(await t);
        }
        async Task Response(string path,object data,string expected=""){
            using var client=await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
            using var stream=client.GetStream();
            using var reader=new StreamReader(stream);
            string first=await reader.ReadLineAsync();
            var query=path.Contains("apikey=");bool ajax=false;
            if(!first.StartsWith(query?path+" HTTP/":path+"?daemonId="+id+"&uuid="+id+"&apikey=mock"))throw new Exception(first);
            var n=0; string line;bool chunk=false;
            while(!String.IsNullOrEmpty(line=await reader.ReadLineAsync())){
                if(line=="X-Requested-With: XMLHttpRequest")ajax=true;
                if(line.StartsWith("Content-Length:"))n=int.Parse(line.Split(':')[1]);
                if(line.Contains("chunked"))chunk=true;
            }
            if(query&&!ajax)throw new Exception("Missing Ajax header");
            if(expected!=""){
                if(chunk)n=Convert.ToInt32(await reader.ReadLineAsync(),16);
                var buf=new char[n];await reader.ReadBlockAsync(buf,0,n);
                if(!new string(buf).Contains(expected))throw new Exception("unexpected request");
            }
            var content=JsonSerializer.Serialize(new{status=200,data});
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: "+content.Length+"\r\n\r\n"+content));
        }
        var state=new { instanceUuid=id,status=3,started=123,config=new {eventTask=new {autoStart=true,autoRestart=false,autoRestartMaxTimes=3}},processInfo=new{pid=16}};
        var task=Call("info");
        await Response("GET /api/instance",state);
        var stamp=(await task).GetProperty("stamp").GetString();
        task=Call("restartOn",stamp);
        await Response("GET /api/instance",state);
        await Response("PUT /api/protected_instance/instance_update",true,"\"autoRestart\":true"); await task;
        task=Call("restart",stamp);await Response("GET /api/instance",state);
        await Response("GET /api/protected_instance/restart",true);await task;
        task=Call("list");await Response("GET /api/files/list",new {total=2,items=new[]{new{name="Station",size=0,type=0},new{name="config.ini",size=25,type=1}}});
        if((await task).GetProperty("items").GetArrayLength()!=1)throw new Exception("file filtering failed");
        var picker=type.GetMethod("Discover",BindingFlags.Static|BindingFlags.NonPublic);
        Task<object> Discover(string node=null,int page=0)=>(Task<object>)picker.Invoke(null,new object[]{binding,node,page,System.Threading.CancellationToken.None});
        var refusal=type.GetMethod("PanelResponse",BindingFlags.Static|BindingFlags.NonPublic);
        using(var denied=new System.Net.Http.HttpResponseMessage(HttpStatusCode.Forbidden)){
            denied.Content=new System.Net.Http.StringContent(JsonSerializer.Serialize(new{status=403,data="The administrator has disabled the use of the API key. Set enableApiKey to true."}));
            try{await (Task)refusal.Invoke(null,new object[]{denied});throw new Exception("Expected API disabled");}
            catch(Exception e)when(e.Message.Contains("enableApiKey")){Console.WriteLine("PASS disabled API text/plain 403");}
        }
        var pending=Discover();
        var item=new {daemonId=id,instanceUuid=id,hostIp="node.example:24444",nickname="One",status=3,stopCommand="private"};
        await Response("GET /api/auth?advanced=true&apikey=mock", new {permission=1,apiKey="private",token="private",instances=new[]{item,item}});
        var data=JsonSerializer.SerializeToElement(await pending);
        if(data.GetProperty("items").GetArrayLength()!=1||data.ToString().Contains("private")||
            data.GetProperty("items")[0].GetProperty("host").GetString()!="node.example:24444")throw new Exception("user discovery");
        pending=Discover();
        await Response("GET /api/auth?advanced=true&apikey=mock",new {permission=10,instances=Array.Empty<object>()});
        await Response("GET /api/overview?apikey=mock",new {remote=new[]{new{uuid=id,ip="node.example",port=24444,available=true}}});
        if(JsonSerializer.SerializeToElement(await pending).GetProperty("nodes").GetArrayLength()!=1)throw new Exception("admin discovery");
        pending=Discover(id,1);
        await Response("GET /api/service/remote_service_instances?daemonId="+id+"&page=2&page_size=50&apikey=mock",new {maxPage=3,data=new[]{state}});
        data=JsonSerializer.SerializeToElement(await pending);
        if(!data.GetProperty("more").GetBoolean()||data.GetProperty("items")[0].GetProperty("daemon").GetString()!=id)throw new Exception("instances");
        Console.WriteLine("PASS user and admin discovery, Ajax, fields, dedup and pagination");
        listener.Stop();
        Console.WriteLine("PASS MCSM info, restart toggle, restart, files and protected directory filtering");
    }
}
