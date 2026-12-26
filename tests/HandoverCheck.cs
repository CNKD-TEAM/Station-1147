// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
// Compile for .NET Framework 4.8. Exercise the deployed Supervisor with this executable as a stand-in game.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
class HandoverCheck {
    static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
    static int Main(string[] args){
        if(args[0]=="fixture"){
            for(int i=0;i<200&&!File.Exists(args[1]);i++)Thread.Sleep(100);
            return 0;
        }
        string root=Path.Combine(Path.GetTempPath(),"station-check-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string exe=Path.Combine(root,"TestGame"+Guid.NewGuid().ToString("N").Substring(0,8)+".exe");
        File.Copy(Assembly.GetExecutingAssembly().Location,exe);
        Type type=Assembly.LoadFrom(args[0]).GetType("Supervisor",true);
        using(var original=Process.Start(new ProcessStartInfo(exe,"fixture original"){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true})){
            try{
                var guard=Activator.CreateInstance(type,new object[]{root,exe,"fixture managed",true});
                Action tick=()=>type.GetMethod("Tick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(guard,null);
                Func<string> status=()=>(string)type.GetProperty("Status").GetValue(guard);
                Func<object> pid=()=>type.GetProperty("Pid").GetValue(guard);
                Action<long,string,bool> apply=(revision,desired,reset)=>type.GetMethod("Apply").Invoke(guard,new object[]{revision,desired,reset,false});
                apply(1,"stopped",false);tick();
                Require(status()=="untracked_process"&&pid()==null,"unexpected existing process");
                apply(2,"running",true);tick();
                Require(status()=="untracked_process"&&!original.HasExited&&pid()==null,"must wait without adopting");
                apply(3,"stopped",false);tick();
                Require(status()=="untracked_process"&&!original.HasExited&&pid()==null,"cancel must not stop existing game");
                apply(4,"running",true);tick();
                File.WriteAllText(Path.Combine(root,"original"),"");
                Require(original.WaitForExit(5000),"test game did not exit");
                tick();Require(status()=="running"&&pid()!=null,"handover failed");
                using(var child=Process.GetProcessById((int)pid())){
                    Require(child.Id!=original.Id,"expected a fresh game");
                    tick();Require(child.Id==(int)pid(),"duplicate launch");
                    apply(5,"stopped",false);
                    File.WriteAllText(Path.Combine(root,"managed"),"");
                    Require(child.WaitForExit(5000),"fixture stop failed");
                    tick();Require(status()=="stopped"&&pid()==null,"stopped game restarted");
                }
                Console.WriteLine("PASS: packaged supervisor waits for local exit, allows cancellation, launches once and respects stop.");
            }finally{
                File.WriteAllText(Path.Combine(root,"original"),"");
                File.WriteAllText(Path.Combine(root,"managed"),"");
                original.WaitForExit(5000);
            }
        }
        foreach(string file in new[]{"original","managed","supervisor.json",Path.GetFileName(exe)}) File.Delete(Path.Combine(root,file));
        Directory.Delete(root);
        return 0;
    }
}
