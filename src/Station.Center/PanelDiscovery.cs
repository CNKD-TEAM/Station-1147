// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;
using System.Text.RegularExpressions;
using static Store;

static partial class InstanceDesk
{
    static bool PanelId(string value)=>Regex.IsMatch(value,@"\A[a-fA-F0-9]{32}\z");
    static string Field(JsonElement e,string key,int max=128){
        if(e.ValueKind!=JsonValueKind.Object||!e.TryGetProperty(key,out var p)||p.ValueKind!=JsonValueKind.String)return "";
        var v=p.GetString()!.Trim();
        return v.Length<=max&&!v.Any(char.IsControl)&&v!="-- Unknown --"?v:"";
    }
    // Project only the fields used by the picker. Account and instance responses contain credentials.
    static async Task<JsonElement> FetchList(Binding b,string route,CancellationToken ct){
        var uri=new Uri(b.Address,"api/"+route+(route.Contains('?')?"&":"?")+"apikey="+Uri.EscapeDataString(b.Key));
        using var req=new HttpRequestMessage(HttpMethod.Get,uri);
        req.Headers.Add("X-Requested-With","XMLHttpRequest");
        using var res=await (b.Public?External:Client).SendAsync(req,ct);
        var result=await PanelResponse(res);
        if(result.ValueKind!=JsonValueKind.Object)
            throw new Problem(502,"未取得实例列表，请检查密钥及权限，或使用手动绑定");
        return result;
    }

    sealed record Choice(string daemon,string instance,string name,string host,string remark,int? status);
    static Choice[] Choices(JsonElement list,string? daemon){
        var items=new Dictionary<(string,string),Choice>();
        if(list.ValueKind!=JsonValueKind.Array)throw new Problem(502,"面板未返回可用的实例列表");
        foreach(var row in list.EnumerateArray()){
            var node=Field(row,"daemonId").ToLowerInvariant();
            if(daemon!=null&&node.Length==0)node=daemon;
            var id=Field(row,"instanceUuid").ToLowerInvariant();
            if(!PanelId(node)||!PanelId(id)||daemon!=null&&node!=daemon)continue;
            var name=Field(row,"nickname");
            if(name==""&&row.TryGetProperty("config",out var cfg))name=Field(cfg,"nickname");
            int? state=row.TryGetProperty("status",out var raw)&&raw.ValueKind==JsonValueKind.Number&&raw.TryGetInt32(out var s)&&s is >=-1 and <=3?s:null;
            items.TryAdd((node,id),new(node,id,name,Field(row,"hostIp",260),Field(row,"remarks"),state));
        }
        return items.Values.OrderBy(x=>x.name).ThenBy(x=>x.instance).ToArray();
    }
    sealed record NodeChoice(string daemon,string host,string remark,bool available);
    static async Task<object> Discover(Binding b,string? daemon,int page,CancellationToken ct){
        if(daemon!=null){
            if(!PanelId(daemon))throw new Problem(400,"节点 ID 无效");
            daemon=daemon.ToLowerInvariant();
            // This route enforces the panel's administrator permission.
            var data=await FetchList(b,$"service/remote_service_instances?daemonId={daemon}&page={page+1}&page_size=50",ct);
            var rows=Choices(data.GetProperty("data"),daemon);
            return new{items=rows,more=page<999&&data.TryGetProperty("maxPage",out var pages)&&pages.GetInt32()>page+1};
        }
        var account=await FetchList(b,"auth?advanced=true",ct);
        var available=account.TryGetProperty("instances",out var list)?Choices(list,null):[];
        var nodes=new Dictionary<string,NodeChoice>();
        var warning="";
        if(account.TryGetProperty("permission",out var role)&&role.ValueKind==JsonValueKind.Number&&role.TryGetInt32(out var level)&&level==10){
            try{
                var overview=await FetchList(b,"overview",ct);
                foreach(var node in overview.GetProperty("remote").EnumerateArray()){
                    var id=Field(node,"uuid").ToLowerInvariant();
                    if(!PanelId(id))continue;
                    var host=Field(node,"ip",253);
                    if(host!=""&&node.TryGetProperty("port",out var port)&&port.ValueKind==JsonValueKind.Number&&port.TryGetInt32(out var num)&&num is >0 and <=65535)host+=":"+num;
                    nodes.TryAdd(id,new(id,host,Field(node,"remarks"),!node.TryGetProperty("available",out var on)||on.ValueKind!=JsonValueKind.False));
                }
            }catch(Exception ex) when(ex is Problem or HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException){
                warning="未取得节点列表，仅显示账号直接授权的实例。";
            }
        }
        return new{items=available,nodes=nodes.Values,warning};
    }
}
