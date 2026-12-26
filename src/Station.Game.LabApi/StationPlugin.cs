// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.IO.Pipes;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using LabApi.Loader.Features.Plugins;
using LabApi.Events.Handlers;
using LabApi.Events.Arguments.PlayerEvents;
using Station.Local;

namespace Station.Game
{
    public sealed class StationPlugin:Plugin
    {
        public override string Name { get{return "Station Governance";} }
        public override string Description { get{return "Applies station-local admission penalties";} }
        public override string Author { get{return "Station";} }
        public override Version Version { get{return new Version(0,2,0);} }
        public override Version RequiredApiVersion { get{return new Version(1,1,7);} }
        sealed class Entry{public long Expiry;public string Reason;}
        volatile Dictionary<string,List<Entry>> policy;
        CancellationTokenSource shutdown;
        readonly Guid boot=Guid.NewGuid();
        public override void Enable(){
            string pipe="Station."+Guid.Parse(Transport.Setting("SERVER_ID")).ToString("N");
            shutdown=new CancellationTokenSource();var stop=shutdown.Token;
            var worker=new Thread(delegate(){Refresh(pipe,stop);});worker.IsBackground=true;worker.Start();
            PlayerEvents.PreAuthenticating+=Check;PlayerEvents.Joined+=Joined;PlayerEvents.Left+=Left;PlayerEvents.Death+=Death;
        }
        public override void Disable(){PlayerEvents.PreAuthenticating-=Check;PlayerEvents.Joined-=Joined;PlayerEvents.Left-=Left;PlayerEvents.Death-=Death;shutdown.Cancel();}
        sealed class GameEvent{public long At;public string Player;public string Kind;}
        readonly Queue<GameEvent> recent=new Queue<GameEvent>();
        long availableSince=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        void Remember(string player,string kind){
            if(string.IsNullOrEmpty(player))return;
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            lock(recent){
                while(recent.Count>0 && recent.Peek().At<now-7200)recent.Dequeue();
                if(recent.Count>=20000)availableSince=Math.Max(availableSince,recent.Dequeue().At+1);
                recent.Enqueue(new GameEvent{At=now,Player=player,Kind=kind});
            }
        }
        void Joined(PlayerJoinedEventArgs e){Remember(e.Player.UserId,"join");}
        void Left(PlayerLeftEventArgs e){Remember(e.Player.UserId,"leave");}
        void Death(PlayerDeathEventArgs e){Remember(e.Player.UserId,"death");if(!object.ReferenceEquals(e.Attacker,null))Remember(e.Attacker.UserId,"kill");}
        string Snapshot(string[] q){
            long end=long.Parse(q[3],CultureInfo.InvariantCulture);string player=Encoding.UTF8.GetString(Convert.FromBase64String(q[2]));
            var matched=new Queue<string>();bool partial;
            lock(recent){partial=availableSince>end-7200;
                foreach(var item in recent)if(item.Player==player && item.At>=end-7200 && item.At<=end){
                    if(matched.Count==100){matched.Dequeue();partial=true;}matched.Enqueue(item.At.ToString(CultureInfo.InvariantCulture)+" "+item.Kind);
                }
            }
            return q[1]+"\n"+(partial?"partial":"complete")+"\n"+string.Join("\n",matched.ToArray());
        }
        void Check(PlayerPreAuthenticatingEventArgs e){
            if(!e.IsAllowed)return;
            var current=policy;
            if(current==null){e.RejectCustom("站点策略正在同步，请稍后重试。");return;}
            List<Entry> entries;if(string.IsNullOrEmpty(e.UserId)||!current.TryGetValue(e.UserId,out entries))return;
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach(var entry in entries)if(entry.Expiry==0||entry.Expiry>now){e.RejectCustom(entry.Reason);return;}
        }
        void Refresh(string name,CancellationToken stop){
            while(!stop.IsCancellationRequested){
                try{
                    using(var cert=Transport.Certificate())
                    using(var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous))
                    using(var timer=new Timer(delegate{pipe.Dispose();},null,8000,Timeout.Infinite)){
                        pipe.Connect(2000);
                        using(var tls=new SslStream(pipe,false,Transport.Verify)){
                            tls.AuthenticateAsClient("station-node",new X509CertificateCollection{cert},SslProtocols.Tls12,false);
                            string payload=Transport.Receive(tls);
                            string[] lines=payload.Split('\n');
                            if(lines[0]!="station-policy-v1")throw new InvalidDataException();
                            string report="";var next=new Dictionary<string,List<Entry>>(StringComparer.Ordinal);
                            for(int i=1;i<lines.Length;i++){
                                if(lines[i].Length==0)continue;
                                var fields=lines[i].Split('\t');if(fields.Length!=4)throw new InvalidDataException();
                                if(fields[0]=="Q"){report=Snapshot(fields);continue;}
                                string uid=Encoding.UTF8.GetString(Convert.FromBase64String(fields[0]));
                                List<Entry> entries;if(!next.TryGetValue(uid,out entries)){entries=new List<Entry>();next.Add(uid,entries);}
                                entries.Add(new Entry{Expiry=long.Parse(fields[1],CultureInfo.InvariantCulture),Reason=Encoding.UTF8.GetString(Convert.FromBase64String(fields[2]))});
                            }
                            if(!stop.IsCancellationRequested){policy=next;Transport.Send(tls,boot.ToString("D")+" "+Transport.Digest(payload)+" "+Convert.ToBase64String(Encoding.UTF8.GetBytes(report)));}
                        }
                    }
                }catch(Exception e){if(!stop.IsCancellationRequested)Console.Error.WriteLine("[Station] Policy: "+e.GetType().Name);}
                stop.WaitHandle.WaitOne(3000);
            }
        }
    }
}



