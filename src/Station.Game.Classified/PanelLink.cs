// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Plugin.Station1147
{
    internal sealed partial class GameSession
    {
        bool cloud;
        string pendingDigest, pendingData;
        long pendingThrough;
        UnityWebRequest BeginRequest(string url,string token,string body)
        {
            var request=body==null?UnityWebRequest.Get(url):new UnityWebRequest(url,"POST");
            try{
            request.timeout=6;
            request.redirectLimit=0;
            request.SetRequestHeader("Authorization","Bearer "+token);
            request.SetRequestHeader("X-Station-Process-Owner","platform");
            if(body!=null){
                request.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                request.downloadHandler=new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type","application/json");
            }
            request.SendWebRequest();
            return request;
            }catch{ request.Dispose();throw; }
        }

        // Keep inventory errors and retries independent of roster and ban delivery.
        IEnumerator ReportAdmins(string root,string url,string token)
        {
            yield return new WaitForSecondsRealtime(4);
            bool reported=false;
            string lastError=null;
            while(Active){
                string data=null,stamp=null,error=null,stage="read",ids=null;
                try{
                    var groupIds=new List<string>();
                    data=PanelAdmins.Read(Path.Combine(root,"admins.ini"),groupIds);
                    ids="["+string.Join(",",groupIds.ToArray())+"]";
                    stage="digest";
                    stamp=PanelAdmins.Digest(data);
                }catch(Exception ex){error=stage+" "+ex.GetType().Name;}
                for(int attempt=0;attempt<2 && error==null;attempt++){
                    UnityWebRequest request=null;
                    try{request=BeginRequest(url+"native-inventory",token,PanelAdmins.Body(stamp,attempt==0?null:data));}
                    catch(Exception ex){error="request "+ex.GetType().Name;}
                    if(request==null)break;
                    using(request){
                        while(Active && !request.isDone)yield return null;
                        if(!Active)yield break;
                        try{
                            if(request.responseCode!=200)error="HTTP "+request.responseCode;
                            else{
                                var response=request.downloadHandler.text.Trim();
                                if(response=="ok")break;
                                if(response!="send"||attempt!=0)error="Unexpected response";
                            }
                        }catch(Exception ex){error="request "+ex.GetType().Name;}
                    }
                }
                if(error==null){
                    UnityWebRequest numbers=null;
                    try{numbers=BeginRequest(url+"native-group-ids",token,ids);}
                    catch(Exception ex){error="group ids "+ex.GetType().Name;}
                    if(numbers!=null){
                        using(numbers){
                            while(Active && !numbers.isDone)yield return null;
                            if(!Active)yield break;
                            if(numbers.responseCode!=204)error="group ids HTTP "+numbers.responseCode;
                        }
                    }
                }
                if(error!=null){
                    if(error!=lastError)Debug.LogWarning("[Station] admins.ini 上报失败，稍后重试。"+error);
                }else if(!reported||lastError!=null){
                    Debug.Log("[Station] admins.ini 身份与头衔已上报。");
                    reported=true;
                }
                lastError=error;
                yield return new WaitForSecondsRealtime(30);
            }
        }

        IEnumerator Market(string root,string url,string token)
        {
            Station.Local.MarketFiles files=null;
            Uri uri=null;Guid server=Guid.Empty;
            try{files=new Station.Local.MarketFiles(root);uri=new Uri(url);server=new Guid(uri.Segments[2].TrimEnd('/'));}
            catch{files=null;}
            if(files==null)yield break;
            while(Active){
                int wait=10;UnityWebRequest request=null;
                try{request=BeginRequest(url+"market",token,files.Report());}catch{wait=30;}
                if(request!=null)using(request){
                    while(Active&&!request.isDone)yield return null;
                    if(!Active)yield break;
                    try{
                        if(request.responseCode==200&&request.downloadHandler.data.Length<=1024){
                            var reply=request.downloadHandler.text;files.Receive(reply,server,uri);
                            if(reply!="idle")wait=1;
                        }else wait=30;
                    }catch{wait=30;}
                }
                yield return new WaitForSecondsRealtime(wait);
            }
        }
        IEnumerator Direct(string path)
        {
            string url=null,token=null;
            try{
                string[] lines=File.ReadAllLines(path);
                if(lines.Length!=3||lines[2].Length!=64||
                    !(lines[0].StartsWith("https://",StringComparison.Ordinal)||
                      lines[0].StartsWith("http://localhost:",StringComparison.Ordinal)||lines[0].StartsWith("http://127.0.0.1:",StringComparison.Ordinal)))
                    throw new ArgumentException("Invalid panel profile");
                token=lines[2];
                url=lines[0]+"/node/"+new Guid(lines[1]).ToString("D")+"/";
            }catch(Exception e){ Debug.LogError("[Station] Direct configuration invalid: "+e.GetType().Name); }
            if(url==null)yield break;
            Debug.Log("[Station] Panel direct mode. No local supervisor required.");
            // Let the game finish loading its initial network components before starting HTTP.
            yield return new WaitForSecondsRealtime(2);
            if(!Active)yield break;
            host.StartCoroutine(Market(Path.GetDirectoryName(Path.GetDirectoryName(path)),url,token));
            host.StartCoroutine(ReportAdmins(Path.GetDirectoryName(Path.GetDirectoryName(path)),url,token));
            int wait=1;
            int postWait=1;
            bool ready=false;
            bool logged=false;
            while(Active){
                bool post=ready&&pendingData!=null;
                ready=false;
                long sent=pendingThrough;
                string body=null;
                if(post){
                    body="{\"boot\":\""+boot.ToString("D")+"\",\"digest\":\""+pendingDigest+
                        "\",\"telemetry\":\""+pendingData.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\t","\\t").Replace("\r","\\r").Replace("\n","\\n")+"\"}";
                    pendingData=null;
                }
                UnityWebRequest request=null;
                try{request=BeginRequest(url+(post?"ack":"policy"),token,body);}
                catch(Exception error){if(wait==1)Debug.LogWarning("[Station] Direct request unavailable: "+error.GetType().Name);}
                bool ok=false;
                if(request!=null)using(request){
                    while(Active && !request.isDone)yield return null;
                    if(!Active)yield break;
                    try{
                        if(post && request.responseCode==204){
                            if(sent>0)live.Confirm(sent);
                            ok=true;
                        }else if(!post && request.responseCode==200){
                            string digest=request.GetResponseHeader("X-Station-Digest");
                            var data=request.downloadHandler.text;
                            if(digest!=null&&digest.Length==64&&data.Length<=4194304){
                                var next=Parse(data);
                                next.Digest=digest;
                                frame=next;
                                ready=true;
                                ok=true;
                            }
                        }
                        if(!ok&&(post?postWait:wait)==1){
                            long code=request.responseCode;
                            string hint=code==403||code==401?"请核对当前逻辑服的直连凭据":
                                code==429?"请求过于频繁，正在降低重试频率":
                                code==0?"请检查域名解析、证书和面板外网连接":"中心未接受请求";
                            Debug.LogWarning("[Station] "+(post?"心跳上报":"策略下载")+" HTTP "+code+"，"+hint);
                        }
                    }catch(Exception error){if(wait==1)Debug.LogWarning("[Station] Direct response rejected: "+error.GetType().Name);}

                }
                if(ok&&post&&!logged){logged=true;Debug.Log("[Station] Direct heartbeat confirmed.");}
                if(post){
                    if(!ok)wait=postWait;
                    postWait=ok?1:Math.Min(30,postWait*2);
                }
                if(!ok)logged=false;
                if(post)pendingData=null;
                if(!ok||!post)yield return new WaitForSecondsRealtime(ok?2.1f:wait);
                wait=ok?1:Math.Min(30,wait*2);
            }
        }
    }
}
