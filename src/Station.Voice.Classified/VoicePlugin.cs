// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Akequ.Plugins;
using Mirror;
using UnityEngine;
using UnityEngine.Networking;

[assembly:System.Reflection.AssemblyVersion("1.0.0.0")]
namespace Plugin.StationVoice
{
    public sealed class Info:PluginInfo
    {
        public override string Name { get { return "Station Voice"; } }
        public override string Id { get { return "com.cnkd.station.voice"; } }
        public override string Version { get { return "1.0.0"; } }
        public override ushort BundleVersion { get { return 1; } }
    }
    public sealed class Initializator:PluginInitializator
    {
        internal static bool server;
        public override void InitServer(){
            server=true;
            var host=UnityEngine.Object.FindFirstObjectByType<CoroutineHandler>();
            if(host!=null)host.StartCoroutine(Spawn());
        }
        public override void InitClient(){server=false;}
        static IEnumerator Spawn(){
            while(UnityEngine.Object.FindFirstObjectByType<RoundManager>()==null)yield return new WaitForSecondsRealtime(.5f);
            yield return new WaitForSecondsRealtime(1);
            PluginAPI.SpawnNetworkedEvent(new Plugin.Additional.StationVoice(),Vector3.zero,Quaternion.identity,Vector3.one);
            Debug.Log("[Station Voice] Requested network event.");
        }
    }
}
namespace Plugin.Additional
{
    public sealed class StationVoice:Akequ.Base.Room
    {
        public override void Init(){
            if(netEvent==null)return;
            if(Plugin.StationVoice.Initializator.server){
                Debug.Log("[Station Voice] Game relay initialized.");
                netEvent.StartCoroutine(Run());
            }else if(!Plugin.StationVoice.Initializator.server){
                Debug.Log("[Station Voice] Receiver initialized.");
                netEvent.StartCoroutine(Listen());
            }
        }
        sealed class StationVoiceFrameV1 {public Guid id;public int offset;public byte[] data;}
        public void Ready_RPC(string job,NetworkConnectionToClient peer){
            Guid playing;
            if(netEvent==null||!Plugin.StationVoice.Initializator.server||peer==null||!Guid.TryParse(job,out playing))return;
            Ready(peer,playing);
        }
        public void VoiceFrame(string job,int offset,string payload){
            Guid id;
            if(netEvent==null||Plugin.StationVoice.Initializator.server||payload==null||payload.Length>5400||offset<0||offset>480000||!Guid.TryParse(job,out id))return;
            try{Frame(new StationVoiceFrameV1{id=id,offset=offset,data=Convert.FromBase64String(payload)});}
            catch(Exception){Debug.LogWarning("[Station Voice] Audio unavailable.");}
        }
        readonly Dictionary<NetworkConnectionToClient,float> listeners=new Dictionary<NetworkConnectionToClient,float>();
        readonly HashSet<NetworkConnectionToClient> started=new HashSet<NetworkConnectionToClient>();
        Guid current;
        int position;
        void Ready(NetworkConnectionToClient peer,Guid playing){
            listeners[peer]=Time.realtimeSinceStartup;
            if(playing!=Guid.Empty&&playing==current)started.Add(peer);
        }
        void Prune(){
            foreach(var peer in new List<NetworkConnectionToClient>(listeners.Keys))
                if(Time.realtimeSinceStartup-listeners[peer]>15){
                    listeners.Remove(peer);started.Remove(peer);
                }
        }
        void Send(StationVoiceFrameV1 m){
            Prune();
            foreach(var peer in new List<NetworkConnectionToClient>(listeners.Keys))
                try{SendToClient("VoiceFrame",peer,m.id.ToString(),m.offset,Convert.ToBase64String(m.data));}catch(Exception){listeners.Remove(peer);started.Remove(peer);}
        }
        void Reset(){
            if(current!=Guid.Empty)Send(new StationVoiceFrameV1{data=new byte[0]});
            current=Guid.Empty;position=0;started.Clear();
        }
        bool Handle(string reply){
            if(reply=="stop"){Reset();return false;}
            if(reply=="wait")return true;
            if(reply=="idle"){current=Guid.Empty;position=0;started.Clear();return false;}
            string[] f=reply.Split('|');Guid id;int offset;
            if(f.Length!=3||!Guid.TryParse(f[0],out id)||id==Guid.Empty||!int.TryParse(f[1],out offset))return false;
            if(id!=current){if(offset!=0)return false;Reset();current=id;}
            if(offset!=position)return false;
            var bytes=Convert.FromBase64String(f[2]);
            if(bytes.Length==0||bytes.Length>4000||position+bytes.Length>480000)return false;
            Send(new StationVoiceFrameV1{id=id,offset=position,data=bytes});
            position+=bytes.Length;return true;
        }
        public IEnumerator Run(){
            string address=null,secret=null;
            try{
                var config=File.ReadAllLines(Path.Combine(Directory.GetParent(Application.dataPath).FullName,"Station","voice.txt"));
                var origin=new Uri(config[0]);var id=new Guid(config[1]);
                if(config.Length==3&&config[2].Length==64&&origin.UserInfo==""&&
                    (origin.Scheme=="https"||origin.Scheme=="http"&&origin.IsLoopback)){
                    address=origin.Scheme+"://"+origin.Authority+"/node/"+id+"/voice";
                    secret=config[2];
                }
            }catch(Exception){Debug.LogWarning("[Station Voice] Missing or invalid server profile.");}
            if(address==null){Debug.LogWarning("[Station Voice] Check the server profile.");yield break;}
            Debug.Log("[Station Voice] Starting relay.");
            bool logged=false;


            while(netEvent!=null){
                Prune();
                float delay=1f;
                using(var request=new UnityWebRequest(address,"POST")){
                    try{
                        string data=current+"|"+position+"|"+listeners.Count+"|"+started.Count;
                        request.uploadHandler=new UploadHandlerRaw(Encoding.ASCII.GetBytes(data));
                        request.downloadHandler=new DownloadHandlerBuffer();request.timeout=4;request.redirectLimit=0;
                        request.SetRequestHeader("Authorization","Bearer "+secret);
                        request.SetRequestHeader("Content-Type","text/plain");
                        request.SendWebRequest();
                    }catch(Exception ex){if(!logged)Debug.LogWarning("[Station Voice] Could not start relay: "+ex.GetType().Name);logged=true;delay=5f;}
                    if(delay<5f){
                        while(netEvent!=null&&!request.isDone)yield return null;
                        if(netEvent==null)yield break;
                        try{
                            if(request.responseCode==200&&request.downloadHandler.data.Length<=6000){
                                if(Handle(request.downloadHandler.text))delay=.14f;
                                if(!logged)Debug.Log("[Station Voice] Relay connected.");
                                logged=true;
                            }else{if(!logged)Debug.LogWarning("[Station Voice] Relay HTTP "+request.responseCode);logged=true;Reset();delay=5f;}
                        }catch(Exception ex){if(!logged)Debug.LogWarning("[Station Voice] Invalid reply: "+ex.GetType().Name);logged=true;Reset();delay=3f;}
                    }
                }
                yield return new WaitForSecondsRealtime(delay);
            }
        }
        static GameObject speaker;
        static readonly List<AudioSource> sources=new List<AudioSource>();
        static readonly List<double> ends=new List<double>();
        static Guid id;
        static double end;
        static int next;
        static bool playing;
        static void Cleanup(bool all){
            for(int i=sources.Count-1;i>=0;i--){
                var s=sources[i];if(!all&&s!=null&&AudioSettings.dspTime<ends[i]+.12)continue;
                if(s!=null){s.Stop();UnityEngine.Object.Destroy(s.clip);UnityEngine.Object.Destroy(s);}
                sources.RemoveAt(i);ends.RemoveAt(i);
            }
        }
        static void Frame(StationVoiceFrameV1 m){
            if(speaker==null)return;
            if(m.id==Guid.Empty||m.id!=id){
                Cleanup(true);id=m.id;next=0;end=0;playing=false;
            }
            if(id==Guid.Empty||m.data==null||m.data.Length==0||m.data.Length>4000||m.offset<next||
               m.offset+m.data.Length>480000||sources.Count>=10)return;
            var samples=new float[m.data.Length];
            for(int i=0;i<samples.Length;i++){
                int v=(~m.data[i])&255;
                int sample=(((v&15)*8+132)<<((v>>4)&7))-132;
                samples[i]=(v>=128?-sample:sample)/32768f;
            }
            var clip=AudioClip.Create("Station broadcast",samples.Length,1,8000,false);
            if(clip==null)return;
            if(!clip.SetData(samples,0)){UnityEngine.Object.Destroy(clip);return;}
            var source=speaker.AddComponent<AudioSource>();source.playOnAwake=false;source.spatialBlend=0;
            source.volume=.8f;source.clip=clip;
            if(end<AudioSettings.dspTime+.02)end=AudioSettings.dspTime+.24;
            source.PlayScheduled(end);end+=samples.Length/8000.0;
            next=m.offset+m.data.Length;sources.Add(source);ends.Add(end);
        }
        static bool Started(){
            foreach(var source in sources)if(source!=null&&source.isPlaying)return true;
            return false;
        }
        IEnumerator Listen(){
            if(speaker!=null)yield break;
            speaker=new GameObject("Station Voice");id=Guid.Empty;playing=false;

            float ping=0;
            try{
                while(netEvent!=null&&speaker!=null){
                    if(!playing&&Started()&&AudioSettings.dspTime>=end-next/8000.0){
                        playing=true;ping=0;
                    }
                    if(Time.realtimeSinceStartup>=ping){
                        SendToServer("Ready_RPC",(playing?id:Guid.Empty).ToString());
                        ping=Time.realtimeSinceStartup+5;
                    }
                    Cleanup(false);
                    yield return new WaitForSecondsRealtime(.1f);
                }
            }finally{
                Cleanup(true);
                if(speaker!=null)UnityEngine.Object.Destroy(speaker);speaker=null;
            }
        }
    }
}
