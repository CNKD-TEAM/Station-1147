// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Row=System.Collections.Generic.Dictionary<string,object>;

static class ClientLauncher {
    public static Window Create(){
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
            var name=new AssemblyName(e.Name).Name;
            if(name!="Microsoft.Web.WebView2.Core"&&name!="Microsoft.Web.WebView2.Wpf")return null;
            using(var file=typeof(ClientLauncher).Assembly.GetManifestResourceStream(name+".dll"))
            using(var bytes=new MemoryStream()){file.CopyTo(bytes);return Assembly.Load(bytes.ToArray());}
        };
        return Open();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static Window Open()=>new LocalClient();
}

sealed class LocalClient:Window {
    const string CapOrigin="https://cap.example.org";
    const string Default="https://station.example.org";
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Station1147","LocalClient");
    static readonly Assembly Self=typeof(LocalClient).Assembly;
    readonly WebView2 browser=new WebView2();
    readonly TextBlock note=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
    readonly DispatcherTimer refresh=new DispatcherTimer{Interval=TimeSpan.FromSeconds(6)};
    readonly HashSet<string> pages=new HashSet<string>{"/workspace.html","/appeal.html","/client-update.html","/v2/index.html","/v2/audit.html","/v2/fleet.html"};
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly StackPanel rows=new StackPanel();
    CoreWebView2 core;
    Uri site;
    Window overlay;
    IntPtr hwnd;
    bool through;
    string toggle,pass;
    int epoch;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] static extern IntPtr ReadStyle(IntPtr h,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")] static extern IntPtr WriteStyle(IntPtr h,int index,IntPtr value);

    static Button Button(string label,Action click){
        var b=new Button{Content=label,Margin=new Thickness(3),Padding=new Thickness(11,5,11,5),Background=Brushes.White,BorderBrush=Brushes.LightGray};
        b.Click+=(s,e)=>click();
        return b;
    }
    public LocalClient(){
        Title="站点 1147  ·  管理中心  D.6.4.4";Width=1200;Height=810;MinWidth=650;MinHeight=480;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;UseLayoutRounding=true;
        FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=13;
        var panel=new DockPanel();
        var tools=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(7,4,7,4)};
        tools.Children.Add(Button("返回",()=>{if(core?.CanGoBack==true)core.GoBack();}));
        tools.Children.Add(Button("工作台",()=>core?.Navigate(new Uri(site,"/workspace.html").AbsoluteUri)));
        tools.Children.Add(Button("刷新",()=>core?.Reload()));
        tools.Children.Add(Button("游戏悬浮窗",Toggle));
        tools.Children.Add(Button("检查更新",()=>core?.Navigate(new Uri(site,"/client-update.html").AbsoluteUri)));
        tools.Children.Add(note);
        DockPanel.SetDock(tools,Dock.Top);panel.Children.Add(tools);panel.Children.Add(browser);Content=panel;
        SourceInitialized+=(s,e)=>{
            hwnd=new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd).AddHook(Hotkey);
            toggle=Bind(1147,32,"空格",7);pass=Bind(1148,80,"P",8);
        };
        refresh.Tick+=(s,e)=>Poll();
        Loaded+=async(s,e)=>{
            try{
                Uri address;
                if(!Uri.TryCreate(Api.Last,UriKind.Absolute,out address)||address.Scheme!="https"||address.AbsolutePath!="/"||address.UserInfo!=""||address.Query!=""||address.Fragment!="")address=new Uri(Default);
                site=address;
                var loader=Path.Combine(Root,"runtime",Self.ManifestModule.ModuleVersionId.ToString("N"));
                Directory.CreateDirectory(loader);
                var path=Path.Combine(loader,"WebView2Loader.dll");
                using(var stream=Self.GetManifestResourceStream("WebView2Loader.dll"))
                using(var bytes=new MemoryStream()){
                    stream.CopyTo(bytes);
                    if(!File.Exists(path)||!File.ReadAllBytes(path).SequenceEqual(bytes.ToArray()))File.WriteAllBytes(path,bytes.ToArray());
                }
                CoreWebView2Environment.SetLoaderDllFolderPath(loader);
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Root,"profile"));
                await browser.EnsureCoreWebView2Async(env);
                core=browser.CoreWebView2;
                core.Settings.UserAgent+=" StationLocal/Windows";
                core.Settings.AreDevToolsEnabled=false;
                core.Settings.IsGeneralAutofillEnabled=false;
                core.Settings.IsPasswordAutosaveEnabled=false;
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=Resource;
                core.NavigationStarting+=(sender,a)=>{
                    var uri=new Uri(a.Uri);
                    if(!LocalPage(uri)){
                        a.Cancel=true;
                        if(a.IsUserInitiated)External(uri);
                    }else {epoch++;overlay?.Close();}
                };
                core.NewWindowRequested+=(sender,a)=>{
                    a.Handled=true;
                    if(!a.IsUserInitiated||!Uri.TryCreate(a.Uri,UriKind.Absolute,out var target))return;
                    if(LocalPage(target))core.Navigate(target.AbsoluteUri);
                    else External(target);
                };
                core.WebMessageReceived+=Receive;
                core.DownloadStarting+=(sender,a)=>{
                    var picker=new Microsoft.Win32.SaveFileDialog{FileName=Path.GetFileName(a.ResultFilePath)};
                    if(picker.ShowDialog(this)==true)a.ResultFilePath=picker.FileName;else a.Cancel=true;
                    a.Handled=true;
                };
                note.Text=site.Host+"    ·    "+(toggle??"请用按钮开关")+"    ·    "+(pass==null?"穿透快捷键被占用":"穿透 "+pass);
                core.Navigate(new Uri(site,"/workspace.html?client=app").AbsoluteUri);
            }catch(Exception failure){
                note.Text="启动失败 · "+failure.GetType().Name;
                browser.Visibility=Visibility.Collapsed;
                panel.Children.Add(Button("请检查 WebView2 运行时。点击打开原管理工具",()=>{
                    var prior=new Workbench();Application.Current.MainWindow=prior;prior.Show();Close();
                }));
            }
        };
        Closed+=(s,e)=>{refresh.Stop();overlay?.Close();UnregisterHotKey(hwnd,1147);UnregisterHotKey(hwnd,1148);browser.Dispose();};
    }
    bool Owned(Uri url)=>url.Scheme==site.Scheme&&url.Authority==site.Authority&&url.UserInfo=="";
    static string PagePath(string path)=>path=="/v2"||path=="/v2/"?"/v2/index.html":path;
    bool LocalPage(Uri uri)=>Owned(uri)&&pages.Contains(PagePath(uri.AbsolutePath));
    static void External(Uri url){
        if(url.Scheme=="https"||url.Scheme=="mailto")try{Process.Start(new ProcessStartInfo(url.AbsoluteUri){UseShellExecute=true});}catch{MessageBox.Show("请在系统浏览器中打开链接。");}
    }
    void Resource(object sender,CoreWebView2WebResourceRequestedEventArgs args){
        var uri=new Uri(args.Request.Uri);
        if(uri.Scheme=="blob"||uri.Scheme=="data")return;
        var path=args.ResourceContext==CoreWebView2WebResourceContext.Document&&Owned(uri)?PagePath(uri.AbsolutePath):uri.AbsolutePath;
        if(args.ResourceContext!=CoreWebView2WebResourceContext.Document&&
            uri.GetLeftPart(UriPartial.Authority)==CapOrigin&&
            (args.Request.Method=="POST"||args.Request.Method=="OPTIONS")&&
            System.Text.RegularExpressions.Regex.IsMatch(path,"^/[A-Za-z0-9_-]+/(challenge|redeem)$"))return;
        if(Owned(uri)&&args.ResourceContext!=CoreWebView2WebResourceContext.Document&&
            (path.StartsWith("/workspace/")||path.StartsWith("/api/")||path.StartsWith("/cap/")||path.StartsWith("/downloads/Station-1147-D.")||path=="/downloads/client-update/windows"))return;
        var source=Owned(uri)&&args.Request.Method=="GET"?Self.GetManifestResourceStream("web"+path):null;
        var ext=Path.GetExtension(path);
        string type=ext==".js"?"text/javascript":ext==".css"?"text/css":ext==".html"?"text/html":ext==".svg"?"image/svg+xml":ext==".png"?"image/png":ext==".wasm"?"application/wasm":"application/octet-stream";
        var policy="default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; worker-src 'self' blob:; connect-src 'self' blob: "+CapOrigin+"; frame-src 'none'; object-src 'none'; base-uri 'none'";
        if(source!=null&&args.ResourceContext==CoreWebView2WebResourceContext.Document&&path=="/workspace.html"){
            // Cap's srcdoc inherits the document CSP. Authorize its script for this load only.
            var bytes=new byte[18];
            using(var random=System.Security.Cryptography.RandomNumberGenerator.Create())random.GetBytes(bytes);
            var nonce=Convert.ToBase64String(bytes);
            const string tag="src=\"/cap-widget-config.js\"";
            string html;
            using(var reader=new StreamReader(source,System.Text.Encoding.UTF8))
                html=reader.ReadToEnd().Replace(tag,"nonce=\""+nonce+"\" "+tag);
            policy=policy.Replace("'wasm-unsafe-eval'","'wasm-unsafe-eval' 'nonce-"+nonce+"'");
            source=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(html));
        }
        args.Response=core.Environment.CreateWebResourceResponse(source,source==null?404:200,source==null?"Missing":"OK",
            "Content-Type: "+type+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: "+policy);
    }
    string Bind(int id,uint key,string name,int fallback){
        if(RegisterHotKey(hwnd,id,0x4003,key))return "Ctrl + Alt + "+name;
        for(int i=fallback;i<=11;i+=2)if(RegisterHotKey(hwnd,id,0x4003,(uint)(111+i)))return "Ctrl + Alt + F"+i;
        return null;
    }
    IntPtr Hotkey(IntPtr h,int msg,IntPtr id,IntPtr arg,ref bool handled){
        if(msg==0x312){
            if(id.ToInt32()==1147)Toggle();
            if(id.ToInt32()==1148)Pierce();
            handled=true;
        }
        return IntPtr.Zero;
    }
    void Pierce(){
        if(overlay==null||pass==null)return;
        IntPtr h=new WindowInteropHelper(overlay).Handle;
        long flags=ReadStyle(h,-20).ToInt64();
        through=!through;
        WriteStyle(h,-20,new IntPtr(through?flags|32L:flags&~32L));
        overlay.Opacity=through?.72:.97;
    }
    void Toggle(){
        if(core==null)return;
        if(overlay!=null){overlay.Close();return;}
        var area=SystemParameters.WorkArea;
        var body=new StackPanel{Margin=new Thickness(12)};
        var heading=new TextBlock{Text="1147    /    实时玩家     ·     只读",FontWeight=FontWeights.Bold,Padding=new Thickness(5,6,0,9)};
        heading.MouseLeftButtonDown+=(s,e)=>overlay?.DragMove();
        body.Children.Add(heading);
        var scroller=new ScrollViewer{Content=rows,MaxHeight=315,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Children.Add(scroller);
        var menu=new StackPanel{Orientation=Orientation.Horizontal};
        if(pass!=null)menu.Children.Add(Button("穿透  "+pass,Pierce));
        menu.Children.Add(Button("关闭",()=>overlay?.Close()));
        body.Children.Add(menu);
        overlay=new Window{Title="1147 · 游戏悬浮窗",Topmost=true,ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None,AllowsTransparency=true,Width=355,Top=area.Top+20,Left=area.Right-380,SizeToContent=SizeToContent.Height,Background=Brushes.Transparent,ResizeMode=ResizeMode.NoResize,Foreground=Brushes.White,Content=new Border{Background=new SolidColorBrush(Color.FromRgb(16,30,53)),CornerRadius=new CornerRadius(14),Child=body}};
        overlay.Closed+=(s,e)=>{epoch++;refresh.Stop();scroller.Content=null;rows.Children.Clear();overlay=null;through=false;};
        overlay.Show();Line("正在核对名单…");refresh.Start();Poll();
    }
    void Line(string label)=>rows.Children.Add(new TextBlock{Text=label,Margin=new Thickness(5,4,5,4),TextWrapping=TextWrapping.Wrap});
    async void Poll(){
        if(overlay==null)return;
        int request=++epoch;
        try{
            await core.ExecuteScriptAsync(@"(async function(){
                let result={};
                try {
                    const r=await fetch('/workspace/admin/v2/live',{cache:'no-store',headers:{'X-Station-Workspace':'1'},signal:AbortSignal.timeout(4800)});
                    if(r.ok)result=await r.json();
                }catch{}
                chrome.webview.postMessage({request:"+request+@",result});
            })()");
        }catch{if(epoch==request){rows.Children.Clear();Line("名单不可用");}}
    }
    void Receive(object sender,CoreWebView2WebMessageReceivedEventArgs args){
        if(overlay==null||!Owned(new Uri(args.Source)))return;
        var message=json.Deserialize<Row>(args.WebMessageAsJson);
        if(message.S("request")!=epoch.ToString())return;
        rows.Children.Clear();
        var result=message.Get("result") as Row;
        if(result==null||result.Get("servers")==null){Line("请检查登录状态、实时玩家权限和网络。");return;}
        foreach(var server in result.All("servers")){
            var current=server.Get("seen")!=null&&Convert.ToInt64(server.Get("ttl"))>0;
            Line(server.S("name")+"  ·  "+(current?server.All("players").Count()+" 人":"名单已过期"));
            if(current)foreach(var p in server.All("players")){
                var uid=p.S("uid");var id=server.S("id");
                if(!Guid.TryParse(id,out _)||!uid.All(char.IsDigit))continue;
                var link=Button(p.S("nickname")+" · UID "+uid+"   "+p.S("role"),()=>{
                    if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
                    Activate();core.Navigate(new Uri(site,"/v2/index.html#/player/"+id+"/"+uid).AbsoluteUri);overlay?.Close();
                });
                link.ToolTip="返回管理台核对玩家档案";rows.Children.Add(link);
            }
        }
        if(rows.Children.Count==0)Line("暂无授权服");
    }
}
