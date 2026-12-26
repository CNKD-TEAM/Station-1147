// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Reflection;
using System.Net;
using System.Text;
using System.Security.Cryptography;

static class InstallerCheck
{
    static void Main(string[] args){
        var uri=new Uri(args[0]+"/station/setup/exchange");
        if(!uri.IsLoopback||uri.Scheme!="https")throw new InvalidOperationException("Expected fixture HTTPS endpoint.");
        string folder=Directory.GetCurrentDirectory();
        var path=Path.Combine(folder,"installer.exe");
        var bytes=File.ReadAllBytes(path);
        var key=Encoding.ASCII.GetString(bytes,bytes.Length-64,64);
        var t=Assembly.LoadFile(path).GetType("Setup");
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var request=(HttpWebRequest)WebRequest.Create(uri);
        request.ServerCertificateValidationCallback=(sender,cert,chain,error)=>{
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(cert.GetRawCertData())).Replace("-","")==args[3];
        };
        var fetch=t.GetMethod("Fetch",BindingFlags.Static|BindingFlags.NonPublic);
        var zip=(byte[])fetch.Invoke(null,new object[]{request,key});
        File.WriteAllBytes(Path.Combine(folder,"install.zip"),zip);
        var parameters=new object[]{folder,args[1],args[2],zip};
        t.GetMethod("Install").Invoke(null,parameters);
        try{t.GetMethod("Install").Invoke(null,parameters);throw new Exception("Unexpected overwrite");}
        catch(TargetInvocationException error) when(error.InnerException is IOException && error.InnerException.Message.Contains("Station")){}
        Console.WriteLine("Downloaded, verified and deployed "+args[1]);
    }
}
