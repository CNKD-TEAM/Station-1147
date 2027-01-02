// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Station.Local;
partial class MarketAgent
{
    public static void Run(string root,Uri url,string token,Guid server){
        MarketFiles files;
        try{files=new MarketFiles(root);}catch{return;}
        for(;;){
            int wait=10000;
            try{
                var req=(HttpWebRequest)WebRequest.Create(url);
                req.AllowAutoRedirect=false;req.Timeout=7000;req.ReadWriteTimeout=7000;req.Method="POST";
                req.ContentType="application/json";req.Headers["Authorization"]="Bearer "+token;
                byte[] body=Encoding.ASCII.GetBytes(files.Report());req.ContentLength=body.Length;
                using(var output=req.GetRequestStream())output.Write(body,0,body.Length);
                using(var response=(HttpWebResponse)req.GetResponse())
                using(var reader=new StreamReader(response.GetResponseStream())){
                    char[] buffer=new char[1025];int count=reader.ReadBlock(buffer,0,buffer.Length);
                    if(count>0&&count<=1024){
                        string reply=new string(buffer,0,count);files.Receive(reply,server,url);
                        if(reply!="idle")wait=300;
                    }
                }
            }catch(WebException e){if(e.Response!=null)e.Response.Close();wait=30000;}
            catch(Exception){wait=30000;}
            Thread.Sleep(wait);
        }
    }
}
