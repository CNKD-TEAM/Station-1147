// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using static Store;

static class MarketPay
{
    internal const string Gateway="https://bbs.sg65.cn/api/pay/";
    internal sealed record Keys(string Merchant,string Private,string Platform);
    internal sealed record Options(bool Enabled,string Method,string Note,int Revision,Keys? Keys);
    internal static bool CanStore(HttpContext h){
        var path=h.RequestServices.GetRequiredService<IConfiguration>()["Station:PanelKeys"];
        if(string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path))return false;
        var root=h.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        return !string.IsNullOrEmpty(root)&&Path.GetRelativePath(root,path).StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal);
    }
    internal static IDataProtector Protector(HttpContext h,string purpose){
        if(!CanStore(h))throw new Problem(503,"请先配置站点目录外的持久化密钥目录 Station:PanelKeys");
        return h.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("Station.Market.1",purpose);
    }
    internal static string Origin(HttpContext h){
        var address=h.RequestServices.GetRequiredService<IConfiguration>()["Workspace:PublicOrigin"];
        return Uri.TryCreate(address,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.UserInfo==""&&u.PathAndQuery=="/"&&u.Fragment==""
            ?u.GetLeftPart(UriPartial.Authority):"";
    }
    static RSA Read(string text,bool secret){
        var rsa=RSA.Create();
        try{
            if(text.StartsWith("-----BEGIN ",StringComparison.Ordinal)){
                if(!secret&&text.Contains("PRIVATE"))throw new CryptographicException();
                rsa.ImportFromPem(text);
            }else{
                byte[] raw=Convert.FromBase64String(text);int used;
                if(secret)rsa.ImportPkcs8PrivateKey(raw,out used);
                else rsa.ImportSubjectPublicKeyInfo(raw,out used);
                if(used!=raw.Length)throw new CryptographicException();
            }
            if(rsa.KeySize<2048)throw new CryptographicException();
            if(secret)rsa.SignData(new byte[]{1},HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            return rsa;
        }catch(Exception e)when(e is CryptographicException or FormatException or ArgumentException){
            rsa.Dispose();throw new Problem(400,secret?"请检查商户 RSA 私钥格式":"请检查平台 RSA 公钥格式");
        }
    }
    static string Print(RSA rsa)=>Convert.ToHexString(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo()))[..20];
    internal static async Task<Options> Load(HttpContext h,NpgsqlConnection c){
        var data=(await Query(c,"SELECT * FROM station_market_settings WHERE singleton")).Single();
        Keys? keys=null;
        if(data["credentials"] is byte[] blob){
            try{keys=JsonSerializer.Deserialize<Keys>(Protector(h,"payment").Unprotect(blob));}
            catch(CryptographicException){throw new Problem(503,"无法读取支付配置，请检查中心密钥目录");}
        }
        return new((bool)data["enabled"]!,(string)data["method"]!,(string)data["note"]!,(int)data["revision"]!,keys);
    }
    internal static object Summary(HttpContext h,Options opt){
        string client="",platform="";
        if(opt.Keys is Keys k){
            using var a=Read(k.Private,true);using var b=Read(k.Platform,false);
            client=Print(a);platform=Print(b);
        }
        return new {enabled=opt.Enabled,method=opt.Method,note=opt.Note,revision=opt.Revision,merchant=opt.Keys?.Merchant,
                    client,platform,gateway=Gateway,origin=Origin(h),storage=CanStore(h)};
    }
    internal static async Task Save(HttpContext h,NpgsqlConnection c,JsonElement b){
        var o=await Load(h,c);
        var enabled=b.TryGetProperty("enabled",out var en)&&en.ValueKind==JsonValueKind.True;
        var method=Input.Text(b,"method",32);
        var channels=method.Split(',');
        if(channels.Distinct().Count()!=channels.Length||channels.Any(k=>k is not ("alipay" or "wxpay" or "qqpay")))throw new Problem(400,"请选择有效的收款方式");
        string Field(string name,int max)=>Input.Text(b,name,max,false).Trim();
        var merchant=Field("merchant",20);var pk=Field("privateKey",8192);var pub=Field("platformKey",4096);
        if(!b.TryGetProperty("revision",out var rev)||!rev.TryGetInt32(out int n)||n!=o.Revision)throw new Problem(409,"配置已更新，请刷新");
        if(o.Keys!=null&&o.Keys.Merchant!=merchant&&(pk==""||pub==""))throw new Problem(400,"更换商户请同时填写两项密钥");
        if(pk=="")pk=o.Keys?.Private??"";
        if(pub=="")pub=o.Keys?.Platform??"";
        byte[]? secret=null;
        if(enabled||merchant!=""||pk!=""||pub!=""){
            if(!Regex.IsMatch(merchant,@"^[1-9][0-9]{0,17}$"))throw new Problem(400,"商户 ID 应为数字");
            using var a=Read(pk,true);using var p=Read(pub,false);
            if(Print(a)==Print(p))throw new Problem(400,"请填写支付平台公钥，不能填商户自己的公钥");
            if(enabled&&Origin(h)=="")throw new Problem(409,"请先设置中心的 HTTPS 公网地址");
            if(o.Keys!=null&&o.Keys.Merchant!=merchant&&(await Query(c,"SELECT 1 FROM station_market_order WHERE status IN ('pending','paid') LIMIT 1")).Count>0)
                throw new Problem(409,"有未处理的订单，请先核对原商户订单");
            secret=Protector(h,"payment").Protect(JsonSerializer.SerializeToUtf8Bytes(new Keys(merchant,pk,pub)));
        }
        await Query(c,"UPDATE station_market_settings SET enabled=@p0,method=@p1,note=@p2,credentials=@p3::bytea,revision=revision+1",enabled,method,Field("note",300),secret);
    }
    static byte[] Canonical(Dictionary<string,string> fields)=>Encoding.UTF8.GetBytes(string.Join("&",fields
        .Where(p=>p.Key is not ("sign" or "sign_type")&&p.Value.Length!=0)
        .OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value)));
    static Dictionary<string,string> Sign(Keys keys,Guid id,Dictionary<string,string> fields){
        fields["pid"]=keys.Merchant;fields["out_trade_no"]=id.ToString("N");
        fields["timestamp"]=DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        fields["sign_type"]="RSA";
        using var rsa=Read(keys.Private,true);
        fields["sign"]=Convert.ToBase64String(rsa.SignData(Canonical(fields),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
        return fields;
    }
    internal static object Checkout(HttpContext h,Options o,Guid id,int cents,string method){
        string origin=Origin(h);
        if(!o.Enabled||o.Keys==null||!o.Method.Split(',').Contains(method)||origin=="")throw new Problem(409,"中心尚未启用该收款方式");
        var fields=Sign(o.Keys,id,new(){
            ["name"]="Station 1147 插件授权",["money"]=(cents/100m).ToString("0.00",CultureInfo.InvariantCulture),
            ["type"]=method,["notify_url"]=origin+"/market/pay/notify",["return_url"]=origin+"/market/pay/return"});
        return new {id,url=QueryHelpers.AddQueryString(Gateway+"submit",fields.Select(p=>new KeyValuePair<string,string?>(p.Key,p.Value))),fields,action=Gateway+"submit"};
    }
    internal static void Map(WebApplication app){
        app.MapGet("/market/pay/notify",(Delegate)Notify);
        app.MapGet("/market/pay/return",()=>Results.Redirect("/workspace.html?login=owner&page=developer"));
    }
    static async Task<IResult> Notify(HttpContext h,NpgsqlDataSource db){
        h.Response.Headers.CacheControl="no-store";
        if(h.Request.Query.Any(x=>x.Value.Count!=1))return Results.BadRequest();
        var fields=h.Request.Query.ToDictionary(p=>p.Key,p=>p.Value.ToString(),StringComparer.Ordinal);
        try{
            await using var c=await db.OpenConnectionAsync();
            var opt=await Load(h,c);
            await Receipt(c,opt,fields,false);
            return Results.Text("success");
        }catch(Problem p){return Results.Text("fail",statusCode:p.Status);}
    }
    internal static async Task Check(HttpContext h,NpgsqlConnection c,Guid id){
        var o=await Load(h,c);
        if(o.Keys==null)throw new Problem(409,"中心尚未配置支付");
        if((await Query(c,"SELECT 1 FROM station_market_order WHERE id=@p0 AND merchant=@p1",id,o.Keys.Merchant)).Count==0)throw new Problem(404,"订单不存在");
        try{
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=65536};
            using var response=await client.PostAsync(Gateway+"query",new FormUrlEncodedContent(Sign(o.Keys,id,new())),h.RequestAborted);
            response.EnsureSuccessStatusCode();
            using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
            var fields=new Dictionary<string,string>();
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)throw new JsonException();
            foreach(var p in doc.RootElement.EnumerateObject()){
                if(p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null)continue;
                if(!fields.TryAdd(p.Name,p.Value.ToString()))throw new JsonException();
            }
            if(fields.GetValueOrDefault("out_trade_no")!=id.ToString("N"))throw new Problem(409,"平台没有返回匹配的订单");
            await Receipt(c,o,fields,true);
        }catch(Exception e)when(e is HttpRequestException or OperationCanceledException or JsonException){
            throw new Problem(502,"支付查询暂不可用，请稍后重试");
        }
    }
    static async Task Receipt(NpgsqlConnection c,Options o,Dictionary<string,string> f,bool query){
        string V(string name)=>f.GetValueOrDefault(name,"");
        if(o.Keys==null||V("pid")!=o.Keys.Merchant||V("sign_type")!="RSA"||
           !Guid.TryParseExact(V("out_trade_no"),"N",out var id)||!Regex.IsMatch(V("trade_no"),"^[a-zA-Z0-9_-]{1,96}$")||
           !Regex.IsMatch(V("timestamp"),"^[0-9]{10}$")||Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds()-long.Parse(V("timestamp")))>300||
           !Regex.IsMatch(V("money"),@"^[0-9]{1,8}(\.[0-9]{1,2})?$")||!decimal.TryParse(V("money"),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var money))
            throw new Problem(400,"交易信息不完整或通知已超时");
        using var rsa=Read(o.Keys.Platform,false);
        try{
            if(!rsa.VerifyData(Canonical(f),Convert.FromBase64String(V("sign")),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                throw new Problem(400,"支付通知签名无效");
        }catch(Exception e) when(e is FormatException or CryptographicException){throw new Problem(400,"无法验证支付签名");}
        if(query?V("code")!="0"||V("status") is not ("1" or "2" or "3"):V("trade_status")!="TRADE_SUCCESS")
            throw new Problem(409,"暂未确认支付成功");
        bool partial=V("refundmoney")!=""&&(!decimal.TryParse(V("refundmoney"),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var refund)||refund!=0);
        string status=query&&V("status")=="2"?"refunded":query&&(V("status")=="3"||partial)?"frozen":"paid";
        await using var tx=await c.BeginTransactionAsync();
        var row=(await Query(c,"SELECT * FROM station_market_order WHERE id=@p0 FOR UPDATE",id)).SingleOrDefault();
        if(row==null||!Equals(row["merchant"],V("pid"))||!Equals(row["method"],V("type"))||money*100!=(int)row["cents"]!||
           row["trade"] is string trade&&trade!=V("trade_no"))throw new Problem(409,"订单、渠道或金额不匹配");
        string old=(string)row["status"]!;
        if(old==status||status=="paid"&&old!="pending"||old is "refunded" or "revoked")return;
        try{
            await Query(c,"UPDATE station_market_order SET status=@p1,trade=@p2,paid=coalesce(paid,now()) WHERE id=@p0",id,status,V("trade_no"));
        }catch(PostgresException e)when(e.SqlState=="23505"){throw new Problem(409,"交易已记账");}
        await Audit(c,null,"payment","system","market.receipt",id.ToString(),"平台验签",old,status,null);
        await tx.CommitAsync();
    }
}
