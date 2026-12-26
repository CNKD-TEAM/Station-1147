// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Threading;
using System.Web.Script.Serialization;
using Station.Local;

sealed class Supervisor
{
    readonly string exe, statePath, args;
    readonly bool allowForce;
    readonly ClassifiedStartup startup;
    DateTime lastControl;
    readonly Stopwatch roundExit = new Stopwatch();
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly Persisted state;
    Process child;
    string session;
    public string Session { get {lock(gate)return child==null||child.HasExited?null:session;} }
    public int? Pid { get {lock(gate)return child==null||child.HasExited?(int?)null:child.Id;} }
    public void EndSession(long revision,string target)
    {
        lock(gate){
            if(state.Desired!="stopped"||state.Revision!=revision||child==null||child.HasExited||
                string.IsNullOrEmpty(target)||session!=target||child.Id!=state.Pid||
                child.StartTime.ToUniversalTime().Ticks!=state.StartTicks||
                !string.Equals(child.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase))return;
            child.Kill();
            status="stopping";
        }
    }
    volatile string status = "starting";
    bool awaitingCenter;

    public sealed class Persisted
    {
        public Persisted() { Starts = new List<long>(); }
        public string Exe { get; set; }
        public int Pid { get; set; }
        public long StartTicks { get; set; }
        public List<long> Starts { get; set; }
        public bool Halted { get; set; }
        public long Revision { get; set; }
        public string Desired { get; set; }
        public bool Paused { get; set; }
        public long LaunchSerial { get; set; }
        public List<long> StartupRetries { get; set; } = new List<long>();
    }

    readonly object gate = new object();
    public Supervisor(string directory, string executable, string arguments, bool requireCenter = false)
    {
        exe = Path.GetFullPath(executable);
        if (!File.Exists(exe) || !Path.GetExtension(exe).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Configured game executable is unavailable");
        args = arguments ?? "";
        if(requireCenter){
            startup=ClassifiedStartup.Create(exe,args);
            if(startup!=null)args=startup.Arguments;
        }
        awaitingCenter = requireCenter;
        allowForce = Environment.GetEnvironmentVariable("STATION_ALLOW_FORCE_STOP") == "1";
        statePath = Path.Combine(directory, "supervisor.json");
        state = File.Exists(statePath) ? json.Deserialize<Persisted>(File.ReadAllText(statePath)) : new Persisted { Exe = exe };
        if (state == null || !string.Equals(state.Exe, exe, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Process supervisor executable differs from persisted instance");
        if(state.Starts==null)state.Starts=new List<long>();
        if(state.StartupRetries==null)state.StartupRetries=new List<long>();
        child = Recover();
        if(child!=null)session=Guid.NewGuid().ToString("N");
        if (child == null && HasUntrackedGame())
        {
            state.Halted = true;
            status = "untracked_process";
            Save();
        }
    }

    public string Status { get { return status; } }
    public ClassifiedResolution Resolution {get;private set;}
    public void StartResolution(Uri endpoint)
    {
        if(startup==null || endpoint.Scheme!="https" ||
           Environment.GetEnvironmentVariable("STATION_GAME_DNS_FALLBACK")!="1")return;
        Resolution=new ClassifiedResolution(startup,(launch)=>{
            lock(gate)startup.Repaired(launch);
        },Path.Combine(Environment.SystemDirectory,@"drivers\etc\hosts"));
    }
    public void ObserveGame(Guid boot,string telemetry)
    {
        if(startup==null)return;
        lock(gate)if(child!=null)startup.Observe(boot,telemetry,DateTime.UtcNow);
    }
    public long LaunchSerial { get { lock (gate) return state.LaunchSerial; } }

    public bool AfterFailedLaunch(long previousSerial, Action operation)
    {
        lock (gate)
        {
            if (!state.Halted || state.LaunchSerial <= previousSerial || child != null || HasUntrackedGame()) return false;
            operation();
            return true;
        }
    }

    public bool WhileStopped(Action operation)
    {
        lock (gate)
        {
            if (awaitingCenter || state.Desired != "stopped" || (child != null && !child.HasExited) || HasUntrackedGame()) return false;
            operation();
            return true;
        }
    }

    public void Apply(long revision, string desired, bool reset, bool paused=false)
    {
        if (revision < 0 || (desired != null && desired != "running" && desired != "stopped")) return;
        lock (gate)
        {
            if (revision < state.Revision) return;
            lastControl=DateTime.UtcNow;
            awaitingCenter = false;
            if (revision == state.Revision && state.Desired == desired && state.Paused==paused) return;
            state.Paused=paused;
            state.Revision = revision;
            state.Desired = desired;
            if (reset)
            {
                state.Halted = false;
                state.Starts.Clear();
            }
            Save();
        }
    }

    public void Run()
    {
        while (true)
        {
            try { lock (gate) Tick(); }
            catch (Exception e)
            {
                status = "supervisor_error";
                Console.Error.WriteLine("Game supervisor: " + e.GetType().Name);
            }
            Thread.Sleep(750);
        }
    }

    void Tick()
    {
        if (child != null && child.HasExited)
        {
            if(startup!=null && startup.Ready && state.Desired=="running" && !state.Paused &&
                DateTime.UtcNow.Ticks-state.StartTicks>=TimeSpan.FromMinutes(1).Ticks){
                // Count consecutive launch failures separately from completed, healthy rounds.
                state.Starts.Clear();
                state.StartupRetries.Clear();
                // Clearing the crash counter formerly launched a replacement in this same tick.
                // Give the game time to start its own successor. Recheck process ownership on every tick.
                roundExit.Restart();
                Console.WriteLine("[Station] 已就绪的游戏退出，等待 3 秒后复查进程再启动。");
            }
            string code="未取得";
            try{code=child.ExitCode.ToString();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            Console.WriteLine("[Station] 游戏进程已退出 PID="+state.Pid+"，退出码="+code+
                "，运行秒数="+Math.Max(0,(DateTime.UtcNow.Ticks-state.StartTicks)/TimeSpan.TicksPerSecond));
            child.Dispose();
            child = null;
            state.Pid = 0;
            state.StartTicks = 0;
            stopRequested = DateTime.MinValue;
            Save();
        }
        if (awaitingCenter)
        {
            status = child == null ? "starting" : "running";
            return;
        }
        if (state.Desired == "stopped" && child != null)
        {
            Stop();
            return;
        }
        stopRequested = DateTime.MinValue;
        if (child != null) {
            status = "running";
            if(startup!=null && state.Desired=="running" && !state.Paused && !state.Halted)
                CheckStartup();
            return;
        }
        if (HasUntrackedGame()) { status = "untracked_process"; return; }
        if (state.Desired != "running" || state.Paused) { status = "stopped"; return; }
        if (state.Halted) { status = "restart_limit"; return; }
        if (roundExit.IsRunning)
        {
            if (roundExit.ElapsedMilliseconds < 3000) { status = "cooldown"; return; }
            roundExit.Reset();
        }

        long now = DateTime.UtcNow.Ticks;
        state.Starts.RemoveAll(t => t < now - TimeSpan.FromMinutes(5).Ticks);
        if (state.Starts.Count >= 3)
        {
            state.Halted = true;
            Save();
            status = "restart_limit";
            return;
        }
        int backoff = 2 << state.Starts.Count;
        if (state.Starts.Count > 0 && now - state.Starts[state.Starts.Count - 1] < TimeSpan.FromSeconds(backoff).Ticks)
        {
            status = "cooldown";
            return;
        }
        state.Starts.Add(now);
        state.LaunchSerial++;
        Save();
        var start = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = Path.GetDirectoryName(exe),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.EnvironmentVariables.Remove("STATION_NODE_TOKEN");
        start.EnvironmentVariables.Remove("STATION_ALLOW_FORCE_STOP");
        string gameCert = Environment.GetEnvironmentVariable("STATION_GAME_CERT");
        string gamePeer = Environment.GetEnvironmentVariable("STATION_GAME_PEER_SHA256");
        start.EnvironmentVariables.Remove("STATION_CERT");
        start.EnvironmentVariables.Remove("STATION_PEER_SHA256");
        if (!string.IsNullOrEmpty(gameCert)) start.EnvironmentVariables["STATION_CERT"] = gameCert;
        if (!string.IsNullOrEmpty(gamePeer)) start.EnvironmentVariables["STATION_PEER_SHA256"] = gamePeer;
        try { child = Process.Start(start); }
        catch(System.ComponentModel.Win32Exception e){
            status="supervisor_error";
            var hint=e.NativeErrorCode==5?"检查游戏目录权限":e.NativeErrorCode==740?"启动项要求提升权限，请检查兼容性设置":
                e.NativeErrorCode==2||e.NativeErrorCode==3?"检查游戏文件路径":e.NativeErrorCode==193?"检查可执行文件版本":"检查 Windows 事件日志";
            Console.Error.WriteLine("[Station] 启动游戏失败，Windows 错误 "+e.NativeErrorCode+"，"+hint+"。");
            return;
        }
        if (child == null) throw new InvalidOperationException("Process did not start");
        session=Guid.NewGuid().ToString("N");
        state.Pid = child.Id;
        state.StartTicks = child.StartTime.ToUniversalTime().Ticks;
        if(startup!=null)startup.Begin(child.StartTime.ToUniversalTime());
        status = "running";
        Save();
    }

    void CheckStartup()
    {
        var now=DateTime.UtcNow;
        if(now<lastControl || (now-lastControl).TotalSeconds>12 || !startup.Failed(now))return;
        state.StartupRetries.RemoveAll(t=>t<now.AddMinutes(-15).Ticks);
        if(state.StartupRetries.Count>=2 || state.Starts.FindAll(t=>t>=now.AddMinutes(-5).Ticks).Count>=3){
            // Preserve rate limits. After cooldown recheck the fresh roster, log, UDP port and PID.
            var next=now.AddSeconds(15);
            foreach(var t in state.StartupRetries)if(t<=now.Ticks&&t>=now.AddMinutes(-15).Ticks){
                if(state.StartupRetries.Count>=2 && next.Ticks<t+TimeSpan.FromMinutes(15).Ticks)
                    next=new DateTime(t,DateTimeKind.Utc).AddMinutes(15).AddSeconds(1);
                break;
            }
            if(state.Starts.FindAll(t=>t>=now.AddMinutes(-5).Ticks).Count>=3 && next<now.AddMinutes(5))
                next=now.AddMinutes(5).AddSeconds(1);
            startup.RetryAfter(next);
            Console.Error.WriteLine("[Station] 主服务器异常，保留当前进程。冷却至 "+next.ToLocalTime().ToString("HH:mm:ss")+" 后重新核验。");
            return;
        }
        if(child.HasExited || child.Id!=state.Pid || child.StartTime.ToUniversalTime().Ticks!=state.StartTicks ||
            !string.Equals(child.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase))return;
        state.StartupRetries.Add(now.Ticks);
        Save();
        startup.Disarm();
        Console.Error.WriteLine("[Station] 主服务器 504 或 DNS 已修复，游戏一直未监听且无玩家。重试 "+state.StartupRetries.Count+"/2。");
        child.Kill();
        status="stopping";
    }

    DateTime stopRequested;
    void Stop()
    {
        if (stopRequested == DateTime.MinValue)
        {
            stopRequested = DateTime.UtcNow;
            child.CloseMainWindow();
        }
        if (DateTime.UtcNow - stopRequested < TimeSpan.FromSeconds(20))
        {
            status = "stopping";
            return;
        }
        if (allowForce)
        {
            child.Kill();
            status = "stopping";
        }
        else status = "stop_requires_operator";
    }

    Process Recover()
    {
        if (state.Pid == 0) return null;
        Process process = null;
        try
        {
            process = Process.GetProcessById(state.Pid);
            if (process.StartTime.ToUniversalTime().Ticks == state.StartTicks &&
                string.Equals(process.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) return process;
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        if (process != null) process.Dispose();
        return null;
    }

    bool HasUntrackedGame()
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
        try
        {
            foreach (Process process in processes)
            {
                try
                {
                    if (!process.HasExited && string.Equals(process.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { return true; }
                catch (SecurityException) { return true; }
            }
            return false;
        }
        finally { foreach (Process process in processes) process.Dispose(); }
    }

    void Save()
    {
        string temp = statePath + ".new";
        File.WriteAllText(temp, json.Serialize(state));
        if (File.Exists(statePath)) File.Replace(temp, statePath, null);
        else File.Move(temp, statePath);
    }
}


