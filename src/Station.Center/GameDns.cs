// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Net;
using System.Net.Sockets;
using Station.Local;

// The catalog is shared. No game host lookup runs inside a policy request.
sealed class GameDns(ILogger<GameDns> log) : BackgroundService
{
    internal static readonly TimeSpan Interval=TimeSpan.FromMinutes(30);
    internal sealed record Catalog(string Revision,Dictionary<string,string[]> Answers,string Wire);
    volatile Catalog current=new("",new(),"");
    public string[] Addresses(string name)=>current.Answers.GetValueOrDefault(name)??[];

    public void SendChanges(HttpContext h)
    {
        var version=h.Request.Headers["X-Station-Dns-Revision"].ToString();
        var snapshot=current;
        if(version.Length==0||snapshot.Wire.Length==0)return;
        h.Response.Headers["X-Station-Dns-Revision"]=snapshot.Revision;
        if(version!=snapshot.Revision)h.Response.Headers["X-Station-Game-Dns"]=snapshot.Wire;
    }

    internal async Task Refresh(Func<string,CancellationToken,Task<IPAddress[]>> resolve,CancellationToken stop)
    {
        var prior=current;
        var next=new Dictionary<string,string[]>(prior.Answers);
        foreach(var name in GameHosts.Names)
        {
            stop.ThrowIfCancellationRequested();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                var ips=await resolve(name+".",timeout.Token);
                var valid=ips.Where(GameHosts.PublicAddress).Select(a=>a.ToString()).Distinct().Order(StringComparer.Ordinal).ToList();
                if(valid.Count==0){log.LogWarning("No public IPv4 for {Host}, retaining previous result",name);continue;}
                // Round-robin reordering, or changes to unused IPs, do not require a hosts rewrite.
                if(prior.Answers.TryGetValue(name,out var old)&&valid.Remove(old[0]))valid.Insert(0,old[0]);
                next[name]=valid.Take(4).ToArray();
            }
            catch(Exception ex) when(!stop.IsCancellationRequested && ex is SocketException or OperationCanceledException)
            {
                log.LogWarning("DNS refresh failed for {Host}, retaining previous result",name);
            }
        }
        var wire=string.Join(";",GameHosts.Names.Where(next.ContainsKey).Select(n=>n+"="+next[n][0]));
        var changed=prior.Wire!=wire;
        current=new(changed?Guid.NewGuid().ToString("N"):prior.Revision,next,wire);
        if(changed)log.LogInformation("Game DNS catalog updated ({Count} hosts)",next.Count);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer=new PeriodicTimer(Interval);
        do {await Refresh(Dns.GetHostAddressesAsync,stop);}
        while(await timer.WaitForNextTickAsync(stop));
    }
}
