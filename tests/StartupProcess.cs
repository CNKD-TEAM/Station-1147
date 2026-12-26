// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;

// Compile as SCP Classified Site.exe inside a fresh temporary directory.
class StartupProcess
{
    static void Main(string[] args)
    {
        if(args.Length!=0){
            File.WriteAllText(@"Logs\Station-Startup.log","Resolving master server host\n<title>alobgames.com | 504: Gateway time-out</title>");
            Thread.Sleep(30000);return;
        }
        string root=Path.Combine(Path.GetTempPath(),"station-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string exe=Path.Combine(root,"SCP Classified Site.exe");
        File.Copy(Assembly.GetExecutingAssembly().Location,exe);
        Environment.SetEnvironmentVariable("STATION_GAME_PORT","52193");
        var s=new Supervisor(root,exe,"-batchmode -nographics",true);
        var tick=typeof(Supervisor).GetMethod("Tick",BindingFlags.Instance|BindingFlags.NonPublic);
        var startup=(ClassifiedStartup)typeof(Supervisor).GetField("startup",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(s);
        try{
            s.Apply(1,"running",true);
            tick.Invoke(s,null);
            int first=s.Pid.Value;
            Thread.Sleep(800);
            var boot=Guid.NewGuid();
            var now=DateTime.UtcNow;
            startup.Begin(now.AddSeconds(-100));
            for(int i=20;i>=0;i-=5)startup.Observe(boot,"S\tround\tunavailable",now.AddSeconds(-i));
            s.Apply(2,"running",false,true);
            tick.Invoke(s,null);
            if(s.Pid!=first)throw new Exception("paused game changed");
            s.Apply(3,"running",false);
            var state=(Supervisor.Persisted)typeof(Supervisor).GetField("state",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(s);
            state.StartupRetries.Add(now.AddMinutes(-3).Ticks);
            state.StartupRetries.Add(now.AddMinutes(-2).Ticks);
            tick.Invoke(s,null);
            if(s.Pid!=first || !startup.Current(now.AddSeconds(-100)))throw new Exception("cooldown disarmed recovery");
            state.StartupRetries.Clear();
            startup.RetryAfter(now.AddSeconds(-1));
            typeof(ClassifiedStartup).GetField("lastProbe",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(startup,DateTime.MinValue);
            tick.Invoke(s,null);
            Thread.Sleep(4200);tick.Invoke(s,null);
            if(!s.Pid.HasValue || s.Pid==first || s.LaunchSerial!=2)throw new Exception("restart failed");
            Console.WriteLine("PASS: paused process kept, 504 recovered once, PID changed and managed child tracked.");
            int second=s.Pid.Value;
            startup.Observe(Guid.NewGuid(),"S\tround\tstarted",DateTime.UtcNow);
            state.StartTicks=DateTime.UtcNow.AddMinutes(-2).Ticks;
            using(var test=Process.GetProcessById(second)){
                if(test.MainModule.FileName!=exe)throw new Exception("wrong test process");
                test.Kill();test.WaitForExit();
            }
            tick.Invoke(s,null);
            if(s.Pid!=null || s.Status!="cooldown")throw new Exception("relaunch in the exit tick");
            s.Apply(4,"running",false,true);
            Thread.Sleep(3200);tick.Invoke(s,null);
            if(s.Pid!=null)throw new Exception("restart despite pause during handover");
            s.Apply(5,"running",false);
            tick.Invoke(s,null);tick.Invoke(s,null);
            if(s.Pid==null || s.Pid==second || s.LaunchSerial!=3)throw new Exception("replacement count");
            Console.WriteLine("PASS: delayed replacement after a healthy round, pause during cooldown, single relaunch.");
        }finally{
            if(s.Pid.HasValue){
                var child=Process.GetProcessById(s.Pid.Value);
                if(child.MainModule.FileName==exe){child.Kill();child.WaitForExit();}
            }
        }
    }
}
