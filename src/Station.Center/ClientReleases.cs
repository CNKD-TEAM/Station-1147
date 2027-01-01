// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;

// Only these two explicitly published files are eligible. Other files may contain server credentials.
internal static class ClientReleases
{
    internal const string Version = "6.4.2";
    internal const string Tag = "D.6.4.2";
    internal static void Map(WebApplication app)
    {
        Register(app, "windows", "Windows.exe", "application/octet-stream",
            "修复登录时人机验证连接失败，改进验证重试提示。");
        Register(app, "android", "Android.apk", "application/vnd.android.package-archive",
            "修复登录验证和状态栏遮挡。本次请保存并打开 APK，装好后下次更新可直接进入系统安装页。");
    }
    static void Register(WebApplication app,string platform,string suffix,string mime,string notes)
    {
        var name=$"Station-1147-{Tag}-{suffix}";
        var url="/downloads/"+name;
        var path=Path.Combine(AppContext.BaseDirectory,"client-files",name);
        foreach(var previous in new[]{"D.5.13","D.6.0","D.6.1","D.6.2","D.6.3","D.6.4","D.6.4.1"})
            app.MapMethods(url.Replace(Tag,previous),["GET","HEAD"],()=>Results.Redirect(url));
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
            return Results.Ok(new {version=Version,tag=Tag,platform,notes,url,size=file.Length,sha256=hash});
        });
        app.MapMethods(url,["GET","HEAD"],(HttpContext ctx)=>{
            if(!File.Exists(path))return Results.NotFound();
            ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
            ctx.Response.Headers.CacheControl="public,max-age=3600";
            return Results.File(path,mime,name,enableRangeProcessing:true);
        });
    }
}
