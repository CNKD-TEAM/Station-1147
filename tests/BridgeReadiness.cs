// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Threading;

static class BridgeReadiness
{
    static void Check(bool result,string name)
    {
        if(!result)throw new Exception(name);
        Console.WriteLine("OK "+name);
    }
    public static void Main()
    {
        var header="station-live-v1\t1\t10\t0\t0.9.7\n";
        Check(ClassifiedBridge.WorldState(header+"S\tround\twaiting\n").Contains("已就绪"),"ready");
        Check(ClassifiedBridge.WorldState(header+"S\tround\tstarted\r\n").Contains("进行中"),"started CRLF");
        Check(ClassifiedBridge.WorldState(header+"S\tround\tunavailable").Contains("等待回合"),"not ready");
        Check(ClassifiedBridge.WorldState(header+"E\t1\t10\tround\t-\t-\twaiting\n").Contains("尚未收到"),"ignore events");
        var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")));
        string path=Path.Combine(folder.FullName,"config.ini");
        try{
            File.WriteAllText(path,"# port: 1111\r\nport: 5341\r\n");
            Check(ClassifiedRoot.PortNotice(folder.FullName,5341).Contains("一致"),"port matches");
            Check(ClassifiedRoot.PortNotice(folder.FullName,8887).Contains("5341"),"port mismatch");
            File.AppendAllText(path,"port=4000\n");
            Check(ClassifiedRoot.PortNotice(folder.FullName,8887).Contains("未能确定"),"ambiguous port");
            using(var file=File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                int n=0;
                ClassifiedBridge.RetrySharing(()=>{if(++n==2)file.Dispose();return File.ReadAllText(path);});
                Check(n==2,"sharing violation recovered");
            }
            int calls=0;
            try{ClassifiedBridge.RetrySharing<string>(()=>{calls++;throw new IOException("I/O");});}
            catch(IOException){Check(calls==1,"non-lock failure propagates");}
        }
        finally{File.Delete(path);folder.Delete();}
    }
}
