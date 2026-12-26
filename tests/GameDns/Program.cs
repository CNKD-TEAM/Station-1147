// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Station.Local;

var dns=new GameDns(NullLogger<GameDns>.Instance);
const string name="api1.alobgames.com";
static void Check(bool ok){if(!ok)throw new Exception("Unexpected DNS result");}
async Task Refresh(params string[] values){
    int calls=0;
    await dns.Refresh((host,token)=>{
        calls++;
        Check(GameHosts.Allowed(host.TrimEnd('.'))&&token.CanBeCanceled);
        if(values.Length==0)throw new OperationCanceledException();
        return Task.FromResult(values.Select(IPAddress.Parse).ToArray());
    },default);
    Check(calls==5);
}
(string revision,string map) Sync(string version){
    var h=new DefaultHttpContext();
    h.Request.Headers["X-Station-Dns-Revision"]=version;
    dns.SendChanges(h);
    return (h.Response.Headers["X-Station-Dns-Revision"].ToString(),h.Response.Headers["X-Station-Game-Dns"].ToString());
}
Check(GameDns.Interval==TimeSpan.FromMinutes(30));
await Refresh("127.0.0.1","10.0.0.1","::1");
Check(Sync("initial").map=="");
await Refresh("8.8.8.8","9.9.9.9");
var first=Sync("initial");
Check(first.map.Contains(name+"=8.8.8.8")&&Sync("").map=="");
await Refresh("9.9.9.9","8.8.8.8");
Check(Sync(first.revision).map=="");
await Refresh();
await Refresh("192.168.1.1");
Check(Sync(first.revision).map==""&&dns.Addresses(name)[0]=="8.8.8.8");
await Refresh("9.9.9.9");
var changed=Sync(first.revision);
Check(changed.map.Contains(name+"=9.9.9.9")&&changed.revision!=first.revision);
Check(Sync(changed.revision).map==""&&Sync("initial")==changed);
Console.WriteLine("PASS: half-hour refresh, address ordering, failed response, versioned policy and offline catch-up");
