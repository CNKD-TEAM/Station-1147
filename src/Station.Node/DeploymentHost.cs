// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Threading;

sealed class DeploymentHost : ServiceBase
{
    sealed class Worker
    {
        public DeploymentProfile Profile;
        public NodeUpgrade Upgrade;
        public Process Process;
        public int Failures;
        public DateTime Started, RetryAt;
    }

    readonly string manifest;
    readonly ManualResetEvent stop=new ManualResetEvent(false);
    readonly List<Worker> workers=new List<Worker>();
    Thread thread;
    bool single;

    public DeploymentHost(string manifestPath,string name="StationNodeHost")
    {
        manifest=Path.GetFullPath(manifestPath);
        ServiceName=name;
        CanStop=true;
        CanShutdown=true;
    }

    public static void RunConsole(string manifest,bool single=false)
    {
        using(var host=new DeploymentHost(manifest)){
            host.single=single;
            ConsoleCancelEventHandler cancel=delegate(object sender,ConsoleCancelEventArgs args){args.Cancel=true;host.stop.Set();};
            Console.CancelKeyPress+=cancel;
            try{
                host.OnStart(new string[0]);
                if(Console.IsInputRedirected){
                    var input=new Thread(delegate(){
                        string line;
                        while((line=Console.ReadLine())!=null){
                            if(line.Trim()=="stop"){host.stop.Set();return;}
                        }
                    }){IsBackground=true,Name="Station host input"};
                    input.Start();
                }
                host.thread.Join();
            }finally{host.StopWorkers();Console.CancelKeyPress-=cancel;}
        }
    }

    protected override void OnStart(string[] args)
    {
        var profiles=single?new List<DeploymentProfile>{DeploymentProfile.Read(manifest)}:DeploymentProfile.ReadManifest(manifest);
        foreach(var profile in profiles)workers.Add(new Worker{Profile=profile,Upgrade=new NodeUpgrade(profile)});
        thread=new Thread(Watch){IsBackground=true,Name="Station deployment host"};
        thread.Start();
    }

    protected override void OnStop(){StopWorkers();}
    protected override void OnShutdown(){StopWorkers();}

    void Watch()
    {
        try
        {
            while(!stop.WaitOne(0))
            {
                foreach(var worker in workers)
                {
                    try
                    {
                        DateTime now=DateTime.UtcNow;
                        if(worker.Process!=null)
                        {
                            bool updating=worker.Upgrade.Restart(worker.Process);
                            if(!worker.Process.HasExited)continue;
                            worker.Process.Dispose();worker.Process=null;
                            if(now-worker.Started>TimeSpan.FromMinutes(2))worker.Failures=0;
                            if(!updating)Schedule(worker,now);
                        }
                        if(now<worker.RetryAt)continue;
                        worker.Process=worker.Upgrade.Start(single);
                        worker.Started=now;
                    }
                    catch(Exception error)
                    {
                        Schedule(worker,DateTime.UtcNow);
                        Console.Error.WriteLine("Worker "+worker.Profile.ServerId+": "+error.GetType().Name);
                    }
                }
                stop.WaitOne(1000);
            }
        }finally{EndChildren();}
    }

    static void Schedule(Worker worker,DateTime now)
    {
        worker.Failures=Math.Min(worker.Failures+1,6);
        worker.RetryAt=now.AddSeconds(1<<worker.Failures);
    }

    void StopWorkers()
    {
        stop.Set();
        if(thread!=null)thread.Join(9000);
    }

    void EndChildren()
    {
        foreach(var worker in workers)
        {
            var process=worker.Process;
            if(process==null)continue;
            try{if(!process.HasExited)process.Kill();}
            catch(InvalidOperationException){}
            finally{process.Dispose();}
        }
    }
}
