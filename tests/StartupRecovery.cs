// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Text;
using Station.Local;

class StartupRecovery
{
    static void Check(bool good,string message){if(!good)throw new Exception(message);}
    static void Main()
    {
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"station-test-"+Guid.NewGuid().ToString("N"))).FullName;
        string file=Path.Combine(root,"hosts"),log=Path.Combine(root,"Station-Startup.log");
        try{
            const string name="api1.alobgames.com",ip="104.21.13.150";
            const string original="# 测试内容\r\n127.0.0.1 localhost\n";
            File.WriteAllText(file,original,new UTF8Encoding(false));
            foreach(var bad in new[]{"127.0.0.1","169.254.169.254","192.168.1.1","0.0.0.0","::1","8.8.8.8\nx","10.0.0.1"})
                Check(ClassifiedResolution.Edit(original,name,bad,true)==original,"disallowed address");
            Check(ClassifiedResolution.Edit(original,name+".example",ip,true)==original,"invalid host");
            Check(ClassifiedResolution.Edit(original,name,ip,false)==original,"no failure, no override");
            var manual="127.0.0.1 API1.ALOBGAMES.COM # owner";
            Check(ClassifiedResolution.Edit(manual,name,ip,true)==manual,"manual mapping");
            Check(ClassifiedResolution.Edit(original+ip+"\t"+name+" # Station-Classified-until=123\r\n",name,ip,false)==
                original+ip+"\t"+name+" # Station-Classified\r\n","legacy migration");
            var boot=Guid.NewGuid();var now=DateTime.UtcNow.AddSeconds(1);
            const string empty="S\tround\tunavailable\n";
            string text="Resolving master server host\nCurl error 6: Could not resolve host: "+name+
                "\nCurl error 6: Could not resolve host: example.com\n";
            string failure=text+"<title>alobgames.com | 504: Gateway time-out</title>";
            File.WriteAllText(log,failure);
            int port;
            using(var listener=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))){
                port=((IPEndPoint)listener.Client.LocalEndPoint).Port;
                var active=new ClassifiedStartup(log,port,"");active.Begin(now.AddSeconds(-100));
                for(int i=20;i>=0;i-=5)active.Observe(boot,empty,now.AddSeconds(-i));
                Check(!active.Failed(now),"occupied UDP");
            }
            foreach(string scenario in new[]{"plain","ready","player","missing","old","dns","early","stale","repaired","listening"}){
                File.WriteAllText(log,scenario=="dns"||scenario=="repaired"?text:scenario=="listening"?failure+"\nServer listening on port 5341":failure);
                var probe=new ClassifiedStartup(log,port,"");
                var start=now.AddSeconds(scenario=="early"?-40:-100);
                probe.Begin(start);
                if(scenario=="old")File.SetLastWriteTimeUtc(log,start.AddSeconds(-5));
                if(scenario=="player")probe.Observe(boot,"P\t1\t2",now.AddSeconds(-35));
                if(scenario=="ready")probe.Observe(boot,"S\tround\twaiting",now.AddSeconds(-35));
                if(scenario=="repaired")probe.Repaired(start);
                if(scenario!="missing")for(int i=25;i>=(scenario=="stale"?10:0);i-=5)probe.Observe(boot,empty,now.AddSeconds(-i));
                Check(probe.Failed(now)==(scenario=="plain"||scenario=="repaired"),scenario);
                if(scenario=="early"){
                    bool repaired=false;
                    var receiver=new ClassifiedResolution(probe,t=>repaired=t==start,file);
                    var first=Guid.NewGuid().ToString("N");
                    receiver.Receive(first,name+"="+ip+";api2.alobgames.com=8.8.8.8");
                    var permanent=original+ip+"\t"+name+" # Station-Classified\r\n";
                    Check(repaired&&File.ReadAllText(file)==permanent,"permanent failed game host only");
                    receiver.Receive(first,null);
                    receiver.Receive(null,null);
                    Check(File.ReadAllText(file)==permanent,"unchanged or disconnected");
                    foreach(var wire in new[]{name+"=127.0.0.1",name+"=8.8.8.8;evil.example=8.8.4.4",name+"=8.8.8.8;"+name+"=1.1.1.1"}){
                        try{receiver.Receive(Guid.NewGuid().ToString("N"),wire);throw new Exception("accepted invalid DNS response");}
                        catch(InvalidDataException){}
                        Check(receiver.Revision==first&&File.ReadAllText(file)==permanent,"bad revision committed");
                    }
                    probe.Disarm();
                    var resumed=new ClassifiedResolution(probe,t=>{throw new Exception("spurious game restart");},file);
                    resumed.Receive(Guid.NewGuid().ToString("N"),name+"=8.8.4.4");
                    Check(File.ReadAllText(file)==permanent.Replace(ip,"8.8.4.4"),"missed change after restart");
                    File.AppendAllText(file,manual);
                    resumed.Receive(Guid.NewGuid().ToString("N"),name+"="+ip);
                    Check(File.ReadAllText(file)==original+manual,"prefer owner mapping");
                }
            }
            Console.WriteLine("PASS: 504, stale log, DNS, players, readiness, missing heartbeat, UDP, permanent mapping, change, migration, reconnect and scope");
        }finally{File.Delete(log);File.Delete(file);Directory.Delete(root);}
    }
}
