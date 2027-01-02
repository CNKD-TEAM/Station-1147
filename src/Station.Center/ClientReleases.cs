// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;

// Only these two explicitly published files are eligible. Other files may contain server credentials.
internal static class ClientReleases
{
    internal const string Version = "6.4.4";
    internal const string Tag = "D.6.4.4";
    internal const string AndroidVersion = "6.5.1";
    internal const string AndroidTag = "D.6.5.1";
    internal static void Map(WebApplication app)
    {
        const string notes="修复打开实时玩家、玩家目录时跳到外部浏览器的问题。登录有效时可直接在客户端查看玩家。";
        Register(app, "windows", "Windows.exe", "application/octet-stream",notes);
        Register(app, "android", "Android.apk", "application/vnd.android.package-archive",
            "安卓原生内测版。登录、实时玩家、玩家档案和申诉改为应用内操作。部分高级管理功能请继续使用网站。");
    }
    static void Register(WebApplication app,string platform,string suffix,string mime,string notes)
    {
        var tag=platform=="android"?AndroidTag:Tag;
        var version=platform=="android"?AndroidVersion:Version;
        var name=$"Station-1147-{tag}-{suffix}";
        var url="/downloads/"+name;
        var path=Path.Combine(AppContext.BaseDirectory,"client-files",name);
        foreach(var previous in new[]{"D.5.13","D.6.0","D.6.1","D.6.2","D.6.3","D.6.4","D.6.4.1","D.6.4.2","D.6.4.3","D.6.4.4"})
            if(previous!=tag)app.MapMethods(url.Replace(tag,previous),["GET","HEAD"],()=>Results.Redirect(url));
        app.MapGet("/downloads/client-update/"+platform,(HttpContext ctx)=>{
            ctx.Response.Headers.CacheControl="no-store";
            if(!File.Exists(path))return Results.NotFound();
            using var file=File.OpenRead(path);
            if(file.Length==0)return Results.NotFound();
            var info=new FileInfo(path);
            var cache=ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
            var key=(name,file.Length,info.LastWriteTimeUtc.Ticks);
            if(!cache.TryGetValue(key,out var hash)){
                hash=Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
                using var entry=cache.CreateEntry(key);
                entry.AbsoluteExpirationRelativeToNow=TimeSpan.FromMinutes(5);
                entry.Size=1;
                entry.Value=hash;
            }
            return Results.Ok(new {version,tag,platform,notes,url,size=file.Length,sha256=hash});
        });
        app.MapMethods(url,["GET","HEAD"],(HttpContext ctx)=>{
            if(!File.Exists(path))return Results.NotFound();
            ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
            ctx.Response.Headers.CacheControl="public,max-age=3600";
            return Results.File(path,mime,name,enableRangeProcessing:true);
        });
    }
}
