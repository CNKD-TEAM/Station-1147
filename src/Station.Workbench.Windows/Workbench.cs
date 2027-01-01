// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Reflection;
using Row=System.Collections.Generic.Dictionary<string,object>;
[assembly: AssemblyVersion("6.3.0.0")]
[assembly: AssemblyProduct("站点 1147 管理中心")]
static class Data {
 public static object Get(this Row r,string k)=>r!=null&&r.ContainsKey(k)?r[k]:null;
 public static string S(this Row r,string k,string d="")=>string.IsNullOrWhiteSpace(Convert.ToString(r.Get(k)))?d:Convert.ToString(r[k]);
 public static bool B(this Row r,string k)=>r.Get(k) is bool b&&b;
 public static IEnumerable<Row> Rows(this object a)=>(a as object[]??new object[0]).OfType<Row>();
 public static IEnumerable<Row> All(this Row r,string k)=>r.Get(k).Rows();
 public static string Stamp(this Row r,string k)=>DateTime.TryParse(r.S(k),out var d)?d.ToLocalTime().ToString("MM-dd HH:mm:ss"):"—";
 public static string Hex(byte[] b)=>BitConverter.ToString(b).Replace("-","");
 public static string Round(this Row r){
   if(r.B("center_locked"))return "中心锁定";
   if(r.B("update_only"))return "需更新插件";
   if(r.B("maintenance"))return "维护中";
   if(r.B("restart_pending"))return "重启中";
   if(r.Get("plugin_online")!=null&&!r.B("plugin_online"))return r.B("connected")?"等待插件":"离线";
   var s=r.S("round_state",r.S("round"));
   return s=="waiting"?"等待开局":s=="playing"||s=="started"||s=="running"||s=="active"?"回合中":s=="ended"||s=="ending"?"回合结束":s=="unavailable"?"游戏未就绪":s==""?"暂无回报":s;
 }
}
class Expired:Exception{}
class Api:IDisposable {
 public const string Cookie="__Host-station1147";
 public readonly Uri Site;
 readonly HttpClient http;
 readonly CookieContainer jar=new CookieContainer();
 public bool Remember;
 static readonly string Dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Station1147","Native");
 static readonly string SessionPath=Path.Combine(Dir,"session.bin");
 static readonly string Address=Path.Combine(Dir,"center.txt");
 public static string Last{get{try{return File.ReadAllText(Address);}catch{return "https://station.example.org";}}}
 public Api(string origin){
   if(!Uri.TryCreate(origin.Trim(),UriKind.Absolute,out var u)||u.Scheme!="https"||u.UserInfo!=""||u.Query!=""||u.Fragment!=""||u.AbsolutePath!="/")throw new Exception("请输入 HTTPS 中心地址，不带路径。");
   Site=u;
   http=new HttpClient(new HttpClientHandler{CookieContainer=jar,AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate}){BaseAddress=u,Timeout=TimeSpan.FromSeconds(18),MaxResponseContentBufferSize=12*1024*1024};
   http.DefaultRequestHeaders.Add("X-Station-Workspace","1");
   http.DefaultRequestHeaders.UserAgent.ParseAdd("Station-Windows/6.3");
 }
 public void Dispose()=>http.Dispose();
 byte[] Scope=>Encoding.UTF8.GetBytes(Site.AbsoluteUri);
 public static void Forget(){if(File.Exists(SessionPath))File.Delete(SessionPath);}
 public bool Restore(){
   try{var val=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(SessionPath),Scope,DataProtectionScope.CurrentUser));
   if(val.Length!=64)return false;
   jar.Add(Site,new Cookie(Cookie,val,"/"){Secure=true,HttpOnly=true});return Remember=true;}catch{return false;}
 }
 public void Save(){
   Directory.CreateDirectory(Dir);File.WriteAllText(Address,Site.GetLeftPart(UriPartial.Authority));
   if(!Remember){Forget();return;}
   var val=jar.GetCookies(Site)[Cookie]?.Value;
   if(val?.Length!=64)throw new Exception("未收到有效的中心会话");
   File.WriteAllBytes(SessionPath,ProtectedData.Protect(Encoding.UTF8.GetBytes(val),Scope,DataProtectionScope.CurrentUser));
 }
 public async Task<object> Call(string path,object body=null){
   var json=new JavaScriptSerializer{MaxJsonLength=31000000};
   var url=path.StartsWith("/")?path:"/workspace/admin/"+path;
   using(var req=new HttpRequestMessage(body==null?HttpMethod.Get:HttpMethod.Post,url)){
    if(body!=null)req.Content=new StringContent(json.Serialize(body),Encoding.UTF8,"application/json");
    using(var res=await http.SendAsync(req)){
     var s=await res.Content.ReadAsStringAsync();
     if(res.StatusCode==HttpStatusCode.Unauthorized&&path!="/workspace/native/login")throw new Expired();
     var obj=s.Length==0?null:res.Content.Headers.ContentType?.MediaType=="application/json"?json.DeserializeObject(s):null;
     if(!res.IsSuccessStatusCode)throw new Exception((obj as Row).S("error",res.StatusCode==HttpStatusCode.Forbidden?"当前身份无此权限":"中心请求失败 ("+(int)res.StatusCode+")"));
     if(obj==null&&s.Length!=0)throw new Exception("中心返回格式异常，请检查中心地址。");
     return obj;
    }
   }
 }
 public async Task<Row> Get(string path,object body=null)=>(Row)await Call(path,body);
}
class Workbench:Window {
 const string Ink="#1D1D1F",Muted="#606066",Blue="#0066CF",Mint="#005EBB",Cloud="#F5F5F7",Navy="#202022",Soft="#E6F1FF";
 static SolidColorBrush Paint(string s)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
 static T Add<T>(Panel p,T x) where T:UIElement {p.Children.Add(x);return x;}
 static StackPanel Stack(bool row=false)=>new StackPanel{Orientation=row?Orientation.Horizontal:Orientation.Vertical};
 static TextBlock T(string s,double size=14,string color=Ink,bool bold=false)=>new TextBlock{Text=s,Foreground=Paint(color),FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(0,3,0,3),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
 static Border Card(UIElement x,string bg="#FFFFFF",double pad=17)=>new Border{Background=Paint(bg),CornerRadius=new CornerRadius(21),Padding=new Thickness(pad),Margin=new Thickness(0,0,0,12),Child=x};
 static Button Btn(string label,Action run,bool primary=false){
   var b=new Button{Content=label,Background=Paint(primary?Blue:"#F0F0F3"),Foreground=Paint(primary?"#FFFFFF":Ink),Padding=new Thickness(14,9,14,9),BorderThickness=new Thickness(0),Margin=new Thickness(0,3,8,3),FontWeight=FontWeights.SemiBold,Cursor=Cursors.Hand,MinHeight=34};
   var frame=new FrameworkElementFactory(typeof(Border));frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(23));frame.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Button.BackgroundProperty));frame.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Button.PaddingProperty));
   var child=new FrameworkElementFactory(typeof(ContentPresenter));child.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);child.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);frame.AppendChild(child);
   b.Template=new ControlTemplate(typeof(Button)){VisualTree=frame};
   b.MouseEnter+=(s,e)=>b.Opacity=.8;b.MouseLeave+=(s,e)=>b.Opacity=1;
   b.Click+=(s,e)=>run();return b;
 }
 static TextBox Input(string v="")=>new TextBox{Text=v,Padding=new Thickness(10,8,10,8),BorderBrush=Paint("#B8CAE2"),Foreground=Paint(Ink),MinHeight=36,VerticalContentAlignment=VerticalAlignment.Center};
 static ComboBox Combo(string[] items,int i=0)=>new ComboBox{ItemsSource=items,SelectedIndex=i,Padding=new Thickness(10,7,10,7),MinHeight=36,MinWidth=120,Margin=new Thickness(0,3,8,3)};
 static void Label(Panel p,string s,Control input){var t=Add(p,T(s,13,Muted));t.Margin=new Thickness(0,9,0,4);Add(p,input);}
 static ScrollViewer Scroll(UIElement x)=>new ScrollViewer{Content=x,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
 Api api;
 Row me;
 StackPanel list; WrapPanel nav;
 TextBlock note,title;
 TextBox search;
 WrapPanel filters;
 ScrollViewer scroll;
 int page=0,epoch=0,days=7,offset;
 string scope="",query="";
 DateTime renewed;
 bool busy;
 DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(6)};
 [STAThread] public static void Main(){
   ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
   var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
   app.Run(ClientLauncher.Create());
 }
 public Workbench(){
   Title="站点 1147  ·  管理中心   D.6.3.2";Width=1080;Height=780;MinWidth=820;MinHeight=600;WindowStartupLocation=WindowStartupLocation.CenterScreen;
   FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=14;Background=Paint(Cloud);UseLayoutRounding=true;
   Loaded+=(s,e)=>Login(true);
   timer.Tick+=async(s,e)=>{if(!busy&&me!=null&&(IsActive||overlay!=null))await Run(async()=>{
     if(api.Remember&&DateTime.UtcNow-renewed>TimeSpan.FromHours(1))await Renew();
     if(page==0||page==1)await LoadPage(false);
     else if(overlay!=null)await UpdateOverlay();
   });};
   Closed+=(s,e)=>{timer.Stop();Hotkeys(false);HideOverlay();api?.Dispose();};
 }
 async Task Renew(){await api.Call("native-renew",new{});api.Save();renewed=DateTime.UtcNow;}
 static string Error(Exception e)=>e is HttpRequestException||e is TaskCanceledException?"连接中心失败，请检查地址和网络后重试。":e.Message;
 async Task Run(Func<Task> fn){
   if(busy)return;
   busy=true;
   try{await fn();}
   catch(Expired){Api.Forget();Login(false);note.Text="登录已过期或已被撤销，请重新登录。";}
   catch(Exception e){note.Text=Error(e);if(overlay!=null){overlayStatus.Text="刷新失败 · 数据已过期";overlayRows.Children.Clear();}}
   finally{busy=false;}
 }
 void Login(bool resume){
   epoch++;timer.Stop();Hotkeys(false);HideOverlay();me=null;api?.Dispose();api=null;page=offset=0;scope=query="";
   var grid=new Grid{Margin=new Thickness(28),MaxWidth=980,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center};
   grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(445)});
   var left=Stack();var brand=Add(grid,Card(left,Cloud,34));brand.Margin=new Thickness(0,0,0,0);
   Add(left,T("站点 1147",17,Muted,true));var h=Add(left,T("管理中心",35,Ink,true));h.Margin=new Thickness(0,62,0,8);
   Add(left,T("服务器运行状态、在线玩家和管理记录",15,Muted));var sep=Add(left,new Border{Background=Paint("#D9D9DD"),Height=1,Margin=new Thickness(0,55,0,24)});
   Add(left,T("游戏悬浮窗",17,Ink,true));Add(left,T("Ctrl + Alt + 空格   显示或收起",14,Muted));
   Add(left,T("Ctrl + Alt + P        切换鼠标穿透",14,Muted));

   var right=Stack();var box=Add(grid,Card(right,"White",30));Grid.SetColumn(box,1);box.Margin=new Thickness(14,0,0,0);
   Add(right,T("登录工作台",24,Ink,true));
   var address=Input(Api.Last);var email=Input();var password=new PasswordBox{Padding=new Thickness(10,8,10,8),BorderBrush=Paint("#B8CAE2")};var code=Input();
   var role=Combo(new[]{"服主","管理成员","中心管理"});var remember=new CheckBox{Content="保持登录，连续 30 天未使用后失效",IsChecked=true,Margin=new Thickness(0,15,0,10)};
   Label(right,"中心地址",address);Label(right,"登录身份",role);Label(right,"邮箱",email);Label(right,"密码",password);Label(right,"动态码或备用码（已启用两步验证时填写）",code);Add(right,remember);
   note=T("",13,Muted);var status=note;
   var cancel=false;
   Button login=null;
   login=Add(right,Btn("登录",async()=>{
     if(busy){cancel=true;return;}
     if(email.Text.Trim()==""||password.Password==""){status.Text="请填写邮箱和密码。";return;}
     cancel=false;login.Content="取消验证";int version=epoch;
     await Run(async()=>{
       var a=new Api(address.Text){Remember=remember.IsChecked==true};api?.Dispose();api=a;
       status.Text="正在连接中心…";
       var profile=await api.Get("/workspace/site-profile");
       string verifier="";
       if((profile.Get("captcha") as Row).B("login")){
        var bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
        verifier=Data.Hex(bytes);string id;
        using(var sha=SHA256.Create())id=Data.Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(verifier)));
        status.Text="在系统浏览器完成人机验证，随后自动登录。";
        Process.Start(new ProcessStartInfo(new Uri(api.Site,"/native-verify.html#"+id).AbsoluteUri){UseShellExecute=true});
        for(int i=0;;i++){
         if(i>=80)throw new Exception("验证已超时，请重新登录。");
         await Task.Delay(1800);if(cancel||version!=epoch){status.Text="已取消验证";return;}
         if((await api.Get("/workspace/native/status",new{verifier})).B("ready"))break;
        }
       }
       if(cancel)return;
       login.IsEnabled=false;status.Text="正在核对登录身份…";
       await api.Call("/workspace/native/login",new{verifier,role=new[]{"owner","member","platform"}[role.SelectedIndex],email=email.Text.Trim(),password=password.Password,otp=code.Text.Trim(),remember=api.Remember});
       password.Clear();code.Clear();api.Save();renewed=DateTime.UtcNow;await Home();
     });login.Content="登录";login.IsEnabled=true;
   },true));login.IsDefault=true;Add(right,note);
   Content=Scroll(grid);
   if(resume)_=Run(async()=>{api=new Api(Api.Last);if(api.Restore()){status.Text="正在恢复会话…";await Renew();await Home();}});
 }

 static readonly string[] Titles={"服务器","实时玩家","玩家目录","封禁记录","管理时长","游戏日志","操作记录","登录设备","全局封禁","申诉记录"};
 bool Platform=>me.S("role")=="platform";
 bool Member=>me.S("role")=="member";
 async Task Home(){
   me=await api.Get("overview");epoch++;
   var root=new DockPanel{Margin=new Thickness(22,16,22,12)};
   var topBar=new DockPanel();var band=Card(topBar,"White",12);DockPanel.SetDock(band,Dock.Top);Add(root,band);
   var bottom=Stack(true);DockPanel.SetDock(bottom,Dock.Right);Add(topBar,bottom);
   var user=Stack(true);Add(topBar,user);Add(user,T("   1147   ",20,Blue,true));Add(user,T(me.S("name")+"    ",15,Ink,true)).MaxWidth=155;
   nav=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center};
   var dock=Card(nav,"White",6);dock.HorizontalAlignment=HorizontalAlignment.Center;dock.CornerRadius=new CornerRadius(30);DockPanel.SetDock(dock,Dock.Bottom);Add(root,dock);
   if(Member&&me.All("choices").Count()>1){
    var choices=me.All("choices").ToArray();var pick=Add(user,Combo(choices.Select(x=>x.S("name")).ToArray(),Array.FindIndex(choices,x=>x.S("id")== (me.Get("workspace") as Row).S("id"))));
    pick.MaxWidth=164;pick.SelectionChanged+=async(s,e)=>await Run(async()=>{HideOverlay();await api.Call("context",new{context=choices[pick.SelectedIndex].S("id")});api.Save();scope=query="";page=offset=0;await Home();});
   }
   var pages=Enumerable.Range(0,Titles.Length).Where(i=>i==9?CanAppeal||me.B("reviewer"):i==8?me.B("reviewer"):i==0?!Member&&(me.B("platform")||!Platform||me.All("duties").Any()):i==1||i==2?!Platform:i==3||i==4?!Platform||me.B("platform"):true).ToArray();
   if(!pages.Contains(page))page=pages.First();
   foreach(int i in pages){
     var button=Add(nav,Btn(Titles[i],async()=>await Run(async()=>{page=i;scope=query="";offset=0;await LoadPage(true);})));button.Tag=i;button.Height=46;button.Padding=new Thickness(7,5,7,5);button.ToolTip=Titles[i];button.Margin=new Thickness(3,0,3,0);System.Windows.Automation.AutomationProperties.SetName(button,Titles[i]);
   }
   Hotkeys(true);
   Add(bottom,Btn("游戏悬浮窗",ToggleOverlay,true)).ToolTip="显示  "+toggleHint+"    穿透  "+passHint;
   Add(bottom,Btn("退出登录",async()=>await Run(async()=>{try{await api.Call("/workspace/logout",new{});}finally{Api.Forget();Login(false);}})));

   var body=new DockPanel{Margin=new Thickness(6,7,6,12)};Add(root,body);
   var top=new DockPanel();DockPanel.SetDock(top,Dock.Top);Add(body,top);
   var refresh=Btn("刷新   F5",async()=>await Run(()=>LoadPage(false)));DockPanel.SetDock(refresh,Dock.Right);Add(top,refresh);title=Add(top,T("",25,Ink,true));
   filters=new WrapPanel{Margin=new Thickness(0,15,0,10)};DockPanel.SetDock(filters,Dock.Top);Add(body,filters);
   note=T("",13,Muted);DockPanel.SetDock(note,Dock.Bottom);Add(body,note);
   list=Stack();list.Margin=new Thickness(0,4,8,0);scroll=Add(body,Scroll(list));Content=root;
   timer.Start();await LoadPage(true);
 }
 void RowCard(string heading,string value,string detail,params Button[] actions){
    var panel=Stack();var top=Add(panel,new DockPanel());
    var tag=T(value,14,Mint,true);tag.MaxWidth=250;DockPanel.SetDock(tag,Dock.Right);Add(top,tag);
    Add(top,T(heading,16,Ink,true));Add(panel,T(detail,13,Muted));
    var row=new DockPanel();
    if(actions.Length>0){
       var bar=new WrapPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(12,0,0,0),MaxWidth=345};
       DockPanel.SetDock(bar,Dock.Right);Add(row,bar);foreach(var a in actions)Add(bar,a);
    }
    Add(row,panel);Add(list,Card(row));
 }
 void Summary(params string[] values){
    var grid=new System.Windows.Controls.Primitives.UniformGrid{Rows=1};foreach(var value in values){
      var p=Stack();var a=value.Split('|');Add(p,T(a[0],13,Muted));Add(p,T(a[1],23,Ink,true));Add(grid,p);}
    Add(list,Card(grid,"White",24));
 }
 bool AskAction(string label,string target){
   string effect=label switch{
     "同步配置"=>"将向节点下发当前服务器配置。",
     "启动"=>"将请求守护程序启动游戏进程。",
     "安全重启"=>"空服核验通过后，游戏会短暂停止并重新启动。",
     "停服维护"=>"停止游戏并进入维护状态。维护结束前不会自动开服。",
     "结束维护"=>"将退出维护状态，守护程序可按策略恢复运行。",
     "撤销会话"=>"该设备将需要重新登录，其他设备不受影响。",
     _=>"操作将提交至管理中心。"
   };
   var dialog=new Window{Title=label,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=430,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,FontFamily=FontFamily,ShowInTaskbar=false};
   var panel=Stack();panel.Margin=new Thickness(24);dialog.Content=panel;
   Add(panel,T(target,18,Ink,true));Add(panel,T(effect,14,Muted));
   var actions=Add(panel,Stack(true));actions.HorizontalAlignment=HorizontalAlignment.Right;actions.Margin=new Thickness(0,18,0,0);
   var cancel=Add(actions,Btn("取消",()=>dialog.DialogResult=false));
   dialog.Loaded+=(s,e)=>cancel.Focus();
   dialog.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)dialog.DialogResult=false;};
   var submit=Add(actions,Btn(label,()=>dialog.DialogResult=true,true));
   if(label=="停服维护"||label=="撤销会话")submit.Background=Paint("#BC2926");
   return dialog.ShowDialog()==true;
 }
 Button Confirm(string label,string target,string url,object payload)=>Btn(label,async()=>await Run(async()=>{
   if(!AskAction(label,target))return;
   await api.Call(url,payload);await LoadPage(false);note.Text=label+"请求已提交，状态以中心回报为准。";
 }));
 async Task LoadPage(bool init){
    var i=page;
    if(init){
      Rise(scroll);title.Text=i==9&&!CanAppeal?"申诉工单":Titles[i];filters.Children.Clear();list.Children.Clear();scroll.ScrollToTop();
      foreach(var b in nav.Children.OfType<Button>()){bool active=(int)b.Tag==i;b.Background=active?(Brush)Paint(Soft):Brushes.Transparent;b.Foreground=Paint(active?Blue:Muted);var index=(int)b.Tag;
        var tile=Stack(true);
        string[] icons={"\uE968","\uE716","\uE721","\uE711","\uE823","\uE8A5","\uE9D9","\uE772","\uEA18","\uE8BD"};
        var symbol=Add(tile,T(icons[index],18,active?Blue:Muted));symbol.FontFamily=new FontFamily("Segoe MDL2 Assets");
        if(active||ActualWidth>=1040)Add(tile,T("  "+Titles[index],14,active?Blue:Muted,active));if(active)Rise(b);
        b.Content=tile;}
      if(i==3||i==4||i==6&&Member){
       var choices=(await api.Call("community?view=servers&for="+(i==4?"staffRank":"bans"))).Rows().Where(x=>i!=4||x.S("game_kind")=="classified").ToList();
       var opts=choices.Select(x=>new KeyValuePair<string,string>("server="+x.S("id"),x.S("name"))).ToList();
       if(i==3)opts.AddRange(choices.Where(x=>x.S("branch_id")!="").GroupBy(x=>x.S("branch_id")).Select(g=>new KeyValuePair<string,string>("branch="+g.Key,"分服组 · "+g.First().S("branch_name"))));
       if(opts.Count==0){note.Text="暂无可查看的服务器";return;}
       scope=opts[0].Key;var pick=Add(filters,Combo(opts.Select(x=>x.Value).ToArray()));pick.MaxWidth=230;
       pick.SelectionChanged+=async(s,e)=>await Run(async()=>{scope=opts[pick.SelectedIndex].Key;offset=0;await LoadPage(false);});
       if(i==4){var period=Add(filters,Combo(new[]{"近 1 天","近 7 天","近 30 天"},1));days=7;period.SelectionChanged+=async(s,e)=>await Run(async()=>{days=new[]{1,7,30}[period.SelectedIndex];await LoadPage(false);});}
      }
      if(i==3){
         banFilter="";var state=Add(filters,Combo(new[]{"全部状态","有效","已到期","已解除"}));
         state.SelectionChanged+=async(s,e)=>await Run(async()=>{banFilter=new[]{"","active","expired","revoked"}[state.SelectedIndex];offset=0;await LoadPage(false);});
      }
      if(i!=7&&i!=4&&i!=9){
       search=Add(filters,Input());search.Width=205;search.Margin=new Thickness(0,3,8,3);
       search.ToolTip=i==5||i==6?"输入完整玩家 UID":i==0?"按服名筛选":"按昵称或 UID 检索";
       var go=Add(filters,Btn(i==5||i==6?"查 UID":"搜索",async()=>await Run(async()=>{query=search.Text.Trim();offset=0;await LoadPage(false);}),true));
       search.KeyDown+=(s,e)=>{if(e.Key==Key.Enter)go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
      }
    }
    if((i==3||i==4||i==6&&Member)&&scope=="")return;
    note.Text="正在更新…";var q=Uri.EscapeDataString(query);var old=scroll.VerticalOffset;
    if(i==0||i==1){
      var fleet=i==0;var data=await api.Get(fleet?"v2/fleet":"v2/live");
      var rows=data.All(fleet?"rows":"servers").Where(x=>x.Get("retired_at")==null).ToArray();
      list.Children.Clear();
      if(fleet){
       Summary("在用逻辑服|"+rows.Length,"插件在线|"+rows.Count(x=>x.B("plugin_online")),"在线玩家|"+rows.Sum(x=>Convert.ToInt32(x.Get("players"))),"待处理|"+rows.Count(x=>x.B("center_locked")||x.B("update_only")||!x.B("plugin_online")));
       foreach(var r in rows.Where(x=>Contains(x.S("name")+x.S("id")+x.S("workspace")))){
        var buttons=new List<Button>();
        void Op(string label,string action)=>buttons.Add(Confirm(label,r.S("name"),"v2/fleet/"+r.S("id"),new{actor=data.S("actor"),requestId=Guid.NewGuid(),revision=r.Get("revision"),action}));
        bool managed=r.S("process_owner")=="managed";
        if(!r.B("center_locked")&&!r.B("update_only")&&r.S("duty")!="observer"){
         if(r.B("issued"))Op("同步配置","sync");
         if(managed&&r.B("recent")&&!r.B("maintenance")&&!r.B("restart_pending")){
           if(r.S("process_status")=="stopped")Op("启动","start");
           if(r.S("process_status")=="running"&&r.S("players")=="0"&&r.B("process_control_v2"))Op("安全重启","restart");
           if(r.S("process_status")=="running"&&r.S("players")=="0")Op("停服维护","maintain");
         }
         if(r.B("maintenance"))Op("结束维护","end");
        }
        RowCard(r.S("name"),r.Round()+"   ·   "+r.S("players","—")+" 人",
         (managed?"节点守护 "+r.S("node_version","—"):r.B("mcsm")?"MCSManager":"外部托管")+"     插件 "+r.S("plugin_version","—")+"     最近回报 "+r.Stamp("plugin_seen")+
         (r.S("startup_hint")==""?"":"\n"+r.S("startup_hint")),buttons.ToArray());
       }
      }else{
       var people=rows.Where(x=>Convert.ToInt32(x.Get("ttl"))>0).SelectMany(x=>x.All("players").Select(p=>new{p,x})).ToArray();
       Summary("在线玩家|"+people.Length,"有效名单|"+rows.Count(x=>Convert.ToInt32(x.Get("ttl"))>0)+" / "+rows.Length);
       foreach(var z in people.Where(x=>Contains(x.p.S("nickname")+x.p.S("uid")+x.x.S("name")))){
         string id=z.p.S("uid");var buttons=new List<Button>{Btn("复制 UID",()=>Copy(id))};
         bool safe=!z.p.B("isProtected")&&!z.p.B("ambiguous")&&z.p.S("session")!="";
         bool allowed(string permission)=>data.Get("permissions") is object[] perms&&perms.Contains(permission);
         if(safe&&allowed("warning.issue"))buttons.Add(Moderate("警告",false,z.x,z.p));
         if(safe&&allowed("live.kick"))buttons.Add(Moderate("踢出",true,z.x,z.p));
         RowCard(Person(z.p),z.x.S("name"),z.p.S("team","—")+"  ·  "+z.p.S("role","—")+"     "+z.p.S("location")+(z.p.B("isProtected")?"   管理保护":""),buttons.ToArray());
       }
      }
      if(overlay!=null)await UpdateOverlay(data,fleet);
    }else{
      string url=i==2?"v2/players?q="+q+"&offset="+offset:i==3?"community?view=bans&status="+banFilter+"&"+scope+"&q="+q+"&page="+offset:i==4?"community?view=rank&"+scope+"&days="+days:i==5?"game-logs?player="+q:i==6?"audit?player="+q+"&"+scope:i==9?(CanAppeal?"ban-appeals":"/api/appeals"):i==8?"/api/reviews?q="+q:"sessions";
      var data=await api.Call(url);var arr=(data as Row)?.All("rows")??data.Rows();list.Children.Clear();int rank=0;
      foreach(var r in arr){
        if(i==2)RowCard(Person(r),"警告 "+r.S("warnings","—")+"   封禁 "+r.S("bans","—")+"   ·   "+(r.S("status")=="online"?"在线":r.S("status")=="offline"?"离线":"状态未知"),r.S("server_name")+"     最近出现 "+r.Stamp("last_seen"),Btn("复制 UID",()=>Copy(r.S("uid"))));
        if(i==3){
          var state=r.Get("revoked")!=null?"已解除":r.Get("expires")==null?"永久":DateTime.TryParse(r.S("expires"),out var t)&&t<=DateTime.Now?"已到期":"至 "+r.Stamp("expires");
          var actions=new List<Button>{Btn("复制 UID",()=>Copy(r.S("player")))};
          bool global=r.Get("proposal_id")!=null;
          if(global&&state!="已解除"&&state!="已到期"&&CanAppeal)actions.Add(RecordAction(r));
          if(me.B("platform"))actions.Add(RecordAction(r,true));
          RowCard(Person(r),(global?"全局  ·  ":"")+state,r.S("original")+"\n"+r.S("actor_name")+"    "+r.Stamp("at"),actions.ToArray());
        }
        if(i==9)RowCard(Person(r),r.S("status")=="pending"?"待复核":"已处理",r.Stamp("created")+"    "+r.S("body")+"\n"+r.S("decision"),Attachments(r));
        if(i==4){long sec=Convert.ToInt64(r.Get("seconds"));RowCard((++rank)+"    "+r.S("label",r.S("nickname",r.S("uid"))),sec/3600+" 小时 "+sec%3600/60+" 分 "+sec%60+" 秒","UID "+r.S("uid"));}
        if(i==5||i==6)RowCard(r.S("kind",r.S("operation"))+"  ·  "+r.S("server_name","中心"),r.Stamp("at"),i==5?Person(r)+(r.S("other_player")==""?"":"   →   "+r.S("other_nickname",r.S("other_player"))):r.S("actor_name",r.S("actor"))+"   "+r.S("reason"));
        if(i==7)RowCard(r.S("client_label","未命名设备"),r.B("current")?"本机":"",r.Stamp("created_at")+" 登入     "+r.Stamp("expires")+" 到期",r.B("current")?new Button[0]:new[]{Confirm("撤销会话",r.S("client_label"),"sessions/"+r.S("session_id")+"/revoke",new{})});
        if(i==8)RowCard(Person(r),r.Get("revoked")!=null?"已解除":r.S("status"),r.S("description")+"\n"+r.Stamp("created")+"    "+r.S("handler"));
      }
      if(i==2||i==3){
       int step=i==2?arr.Count():1;
       if(offset>0)Add(list,Btn("返回首页",async()=>await Run(async()=>{offset=0;await LoadPage(false);scroll.ScrollToTop();})));
       if((data as Row).B("more"))Add(list,Btn("下一页",async()=>await Run(async()=>{offset+=step;await LoadPage(false);scroll.ScrollToTop();})));
      }
    }
    if(list.Children.Count<=(i<2?1:0))Add(list,T("暂无符合条件的记录",15,Muted));
    note.Text="更新于 "+DateTime.Now.ToString("HH:mm:ss")+"    ·    "+api.Site.Host;
    if(!init)scroll.ScrollToVerticalOffset(old);
 }
 bool CanAppeal=>me.S("role")=="owner"||Member&&me.Get("granted") is object[] grants&&grants.Contains("appeal.submit");
 string banFilter="";
 static System.Windows.Media.Imaging.BitmapImage DecodeShot(byte[] bytes,int width=0){
   using(var stream=new MemoryStream(bytes)){
     var b=new System.Windows.Media.Imaging.BitmapImage();
     b.BeginInit();b.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
     if(width>0)b.DecodePixelWidth=width;b.StreamSource=stream;b.EndInit();b.Freeze();return b;
   }
 }
 void Picture(Window owner,byte[] bytes){
   var image=new Image{Source=DecodeShot(bytes),Stretch=Stretch.Uniform,Cursor=Cursors.Hand};
   var view=new ScrollViewer{Content=image,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
   var d=new Window{Title="申诉截图  ·  单击切换原图与适应窗口",Owner=owner,WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=Math.Min(920,SystemParameters.WorkArea.Width*.9),Height=SystemParameters.WorkArea.Height*.8,Content=view};
   image.MouseLeftButtonUp+=(s,e)=>{bool full=image.Stretch==Stretch.Uniform;image.Stretch=full?Stretch.None:Stretch.Uniform;view.HorizontalScrollBarVisibility=view.VerticalScrollBarVisibility=full?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;};
   d.ShowDialog();
 }
 Button[] Attachments(Row r)=>Enumerable.Range(0,Convert.ToInt32(r.Get("image_count"))).Select(i=>Btn("截图 "+(i+1),async()=>await Run(async()=>{
   var data=await api.Get("appeal-image/"+r.S("id")+"/"+i);
   Picture(this,Convert.FromBase64String(data.S("image")));
 }))).ToArray();
 void PickShots(Window d,StackPanel form,List<byte[]> files){
   var message=T("",12,Muted);
   var tiles=new WrapPanel();
   Action restore=null;
   var undo=Add(form,Btn("撤销移除",()=>restore?.Invoke()));undo.Visibility=Visibility.Collapsed;
   void Count(){message.Text="截图  "+files.Count+" / 10    ·    PNG 或 JPG，每张最多 2 MiB，可点图预览";}
   Add(form,Btn("＋ 添加截图",()=>{
     var pick=new Microsoft.Win32.OpenFileDialog{Filter="图片|*.png;*.jpg;*.jpeg",Multiselect=true};
     if(pick.ShowDialog(d)!=true)return;
     restore=null;undo.Visibility=Visibility.Collapsed;
     int skipped=0;
     foreach(var name in pick.FileNames){
       try{
         if(files.Count>=10||new FileInfo(name).Length>2097152){skipped++;continue;}
         var data=File.ReadAllBytes(name);
         if(files.Any(x=>x.SequenceEqual(data))){skipped++;continue;}
         using(var stream=new MemoryStream(data)){
           var decoder=System.Windows.Media.Imaging.BitmapDecoder.Create(stream,System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,System.Windows.Media.Imaging.BitmapCacheOption.None);
           var info=decoder.Frames[0];
           if(!(decoder is System.Windows.Media.Imaging.PngBitmapDecoder||decoder is System.Windows.Media.Imaging.JpegBitmapDecoder)||info.PixelWidth>8192||info.PixelHeight>8192||(long)info.PixelWidth*info.PixelHeight>8000000){skipped++;continue;}
         }
         var image=new Image{Source=DecodeShot(data,104),Width=92,Height=62,Stretch=Stretch.Uniform};
         files.Add(data);var tile=Add(tiles,Stack());var preview=Add(tile,Btn("",()=>Picture(d,data)));preview.Padding=new Thickness(4);preview.Content=image;
         Add(tile,Btn("移除",()=>{var index=files.IndexOf(data);if(index<0)return;
           files.RemoveAt(index);tiles.Children.Remove(tile);Count();undo.Visibility=Visibility.Visible;
           restore=()=>{files.Insert(index,data);tiles.Children.Insert(index,tile);Count();restore=null;undo.Visibility=Visibility.Collapsed;};}));
       }catch(Exception){skipped++;}
     }
     Count();if(skipped>0)message.Text+="\n已跳过 "+skipped+" 张重复、超限或无法读取的图片";
   }));
   Add(form,message);Count();var list=Add(form,Scroll(tiles));list.MaxHeight=200;
 }
 Button RecordAction(Row item,bool remove=false)=>Btn(remove?"删除误判记录":"提交申诉",async()=>await Run(async()=>{
   var d=new Window{Owner=this,Title=remove?"删除误判记录":"代玩家提交申诉",WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=560,MaxHeight=SystemParameters.WorkArea.Height*.9,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,FontFamily=FontFamily};
   var p=Stack();p.Margin=new Thickness(24);d.Content=Scroll(p);
   Add(p,T(Person(item),17,Ink,true));Add(p,T(item.S("original")+"    "+item.Stamp("at"),14,Muted));
   var why=Input();why.MaxLength=remove?500:2000;why.Height=116;why.TextWrapping=TextWrapping.Wrap;why.AcceptsReturn=true;why.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
   Label(p,remove?"将解除对应处罚并移除同批记录，审计保留。请填写误判原因":"申诉理由及相关证据说明",why);
   var files=new List<byte[]>();if(!remove)PickShots(d,p,files);
   var request=Guid.NewGuid();var error=Add(p,T("",13,"#B31749"));bool sending=false;Exception expired=null;
   bool discard=false;
   var guard=Add(p,Stack(true));guard.Visibility=Visibility.Collapsed;
   Add(guard,T("关闭会清除草稿。",14,Muted));
   Add(guard,Btn("继续编辑",()=>{guard.Visibility=Visibility.Collapsed;why.Focus();}));
   Add(guard,Btn("放弃草稿",()=>{discard=true;d.Close();}));
   d.Closing+=(s,e)=>{
     if(sending){e.Cancel=true;return;}
     if(!discard&&expired==null&&d.DialogResult!=true&&(why.Text.Length>0||files.Count>0)){e.Cancel=true;guard.Visibility=Visibility.Visible;guard.UpdateLayout();guard.BringIntoView();}
   };
   var line=Add(p,Stack(true));var ok=Add(line,Btn(remove?"确认删除":"提交中心复核",()=>{},true));ok.IsEnabled=false;
   why.TextChanged+=(s,e)=>ok.IsEnabled=why.Text.Trim()!="";Add(line,Btn("取消",()=>d.Close()));
   ok.Click+=async(sender,args)=>{
    if(sending)return;
    sending=true;p.IsEnabled=false;error.Text="正在提交…";
    try{
   if(remove)await api.Call("penalty-remove",new{penaltyId=item.S("id"),player=item.S("player"),reason=why.Text.Trim()});
   else{
     var data=new Row{{"penaltyId",item.S("id")},{"server",item.S("server_id")},{"requestId",request},{"body",why.Text.Trim()}};
     if(files.Count>0)data["screenshots"]=files.Select(x=>Convert.ToBase64String(x)).ToArray();
     await api.Call("ban-appeal",data);
   }
      sending=false;d.DialogResult=true;
    }catch(Expired e){expired=e;sending=false;d.DialogResult=false;}
    catch(Exception e){error.Text=Error(e);sending=false;p.IsEnabled=true;}
   };
   if(d.ShowDialog()!=true){if(expired!=null)throw expired;return;}
   if(!remove){page=9;scope=query="";offset=0;}
   await LoadPage(!remove);note.Text=remove?"已移除误判记录":"已提交中心复核";
 }));
 static void Rise(FrameworkElement el){
   if(!SystemParameters.ClientAreaAnimation)return;
   var move=new TranslateTransform();el.RenderTransform=move;
   move.BeginAnimation(TranslateTransform.YProperty,new System.Windows.Media.Animation.DoubleAnimation(9,0,TimeSpan.FromMilliseconds(190)){EasingFunction=new System.Windows.Media.Animation.QuadraticEase()});
 }
 Button Moderate(string label,bool kick,Row server,Row player)=>Btn(label,async()=>await Run(async()=>{
   var d=new Window{Owner=this,Title=label+" · "+server.S("name"),WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=430,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,FontFamily=FontFamily};
   var p=Stack();p.Margin=new Thickness(20);d.Content=p;
   Add(p,T(Person(player),16,Ink,true));var why=Input();why.MaxLength=180;
   Label(p,kick?"踢出原因（玩家将立即断开）":"警告原因（可能触发处罚规则及分服同步）",why);
   var line=Add(p,Stack(true));var ok=Add(line,Btn("确认"+label,()=>d.DialogResult=true,true));ok.IsEnabled=false;
   why.TextChanged+=(a,b)=>ok.IsEnabled=why.Text.Trim()!="";
   Add(line,Btn("取消",()=>d.DialogResult=false));
   if(d.ShowDialog()!=true)return;
   var text=why.Text.Trim();
   await api.Call("/api/servers/"+server.S("id")+(kick?"/live":"/penalties"),new{kind=kick?"kick":"warning",original=text,message=text,reason=text,requestId=Guid.NewGuid(),session=player.S("session"),boot=server.S("boot"),player=player.S("uid")});
   await LoadPage(false);note.Text=label+"请求已提交。";
 }));
 bool Contains(string v)=>v.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
 static string Person(Row r){string id=r.S("uid",r.S("player"));return r.S("nickname")==""?id:r.S("nickname")+"    ·    "+id;}
 void Copy(string id){try{Clipboard.SetText(id);note.Text="已复制 UID";}catch{note.Text="剪贴板忙，请重试";}}

 Window overlay;
 TextBlock overlayStatus;
 StackPanel overlayRows;
 bool through;
 [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr w,int id,uint mods,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr w,int id);
 [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] static extern IntPtr StyleOf(IntPtr w,int index);
 [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")] static extern IntPtr SetStyleOf(IntPtr w,int index,IntPtr style);
 bool toggleKey,passKey;
 string toggleHint,passHint;
 string Bind(int id,uint key,string name,int fallback){
   if(RegisterHotKey(hwnd,id,0x4003,key))return "Ctrl + Alt + "+name;
   for(int f=fallback;f<=11;f+=2)if(RegisterHotKey(hwnd,id,0x4003,(uint)(0x6F+f)))return "Ctrl + Alt + F"+f;
   return null;
 }
 IntPtr hwnd;
 protected override void OnSourceInitialized(EventArgs args){
   base.OnSourceInitialized(args);hwnd=new WindowInteropHelper(this).Handle;
   HwndSource.FromHwnd(hwnd).AddHook((IntPtr w,int msg,IntPtr id,IntPtr arg,ref bool handled)=>{
     if(msg==0x312&&me!=null){if(id.ToInt32()==1147)ToggleOverlay();if(id.ToInt32()==1148)Pass();handled=true;}
     return IntPtr.Zero;
   });
   KeyDown+=(s,e)=>{if(e.Key==Key.F5&&me!=null)_=Run(()=>LoadPage(false));};
 }
 void Hotkeys(bool active){
   if(!active){if(toggleKey)UnregisterHotKey(hwnd,1147);if(passKey)UnregisterHotKey(hwnd,1148);toggleKey=passKey=false;return;}
   if(!toggleKey)toggleKey=(toggleHint=Bind(1147,0x20,"空格",7))!=null;
   if(!passKey)passKey=(passHint=Bind(1148,0x50,"P",8))!=null;
 }
 void HideOverlay(){overlay?.Close();overlay=null;through=false;}
 void Pass(){
   if(overlay==null||!passKey)return;
   var h=new WindowInteropHelper(overlay).Handle;
   var flags=StyleOf(h,-20).ToInt64();through=!through;
   SetStyleOf(h,-20,new IntPtr(through?flags|0x20L:flags&~0x20L));overlay.Opacity=through?.79:.97;
   overlayStatus.Text=through?"鼠标已穿透 · "+passHint+" 恢复":"可拖动标题栏";
 }
 void ToggleOverlay(){
   if(me==null)return;
   if(overlay!=null){HideOverlay();return;}
   var area=SystemParameters.WorkArea;
   overlay=new Window{Title="1147 · 游戏悬浮窗",Width=342,SizeToContent=SizeToContent.Height,MaxHeight=Math.Min(520,area.Height-30),Top=area.Top+20,Left=area.Right-365,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,Topmost=true,ShowInTaskbar=false,ShowActivated=false,ResizeMode=ResizeMode.NoResize,FontFamily=FontFamily,FontSize=12,Opacity=.97};
   var root=Stack();var titleBar=Add(root,new DockPanel{Background=Brushes.Transparent});var close=Btn("×",HideOverlay);DockPanel.SetDock(close,Dock.Right);Add(titleBar,close);
   var text=Add(titleBar,T("1147   /   实时监控",15,"White",true));text.Cursor=Cursors.SizeAll;text.MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)overlay?.DragMove();};
   overlayStatus=Add(root,T("更新中…",12,"#89E5CC"));
   overlayRows=Stack();var sc=Add(root,Scroll(overlayRows));sc.MaxHeight=300;
   var bar=Add(root,new WrapPanel());Add(bar,Btn("折叠 / 展开",()=>sc.Visibility=sc.IsVisible?Visibility.Collapsed:Visibility.Visible));
   if(passKey)Add(bar,Btn("穿透",Pass));else Add(bar,T("穿透热键被占用",12,"White"));
   if(!toggleKey)Add(root,T("显示热键被占用，请从主窗口开关",12,"White"));
   var glass=Card(root,Navy,14);glass.Background=Paint("#F21C1C1E");overlay.Content=glass;overlay.Closed+=(s,e)=>{overlay=null;through=false;};overlay.Show();
   _=Run(()=>UpdateOverlay());
 }
 async Task UpdateOverlay(Row result=null,bool fleet=false){
   var current=overlay;if(current==null)return;
   if(result==null||fleet&&!Platform){
     fleet=Platform;
     try{result=await api.Get(fleet?"v2/fleet":"v2/live");}
     catch(Expired){throw;}
     catch(Exception) when(!Member&&!Platform){result=await api.Get("v2/fleet");fleet=true;}
   }
   if(overlay!=current)return;
   overlayRows.Children.Clear();overlayStatus.Text=DateTime.Now.ToString("HH:mm:ss")+(through?"    穿透中 · "+passHint+" 恢复":"    每 6 秒刷新");
   foreach(var r in result.All(fleet?"rows":"servers").Where(x=>x.Get("retired_at")==null)){
     bool fresh=fleet?r.Get("players")!=null:Convert.ToInt32(r.Get("ttl"))>0;
     string n=fresh?(fleet?r.S("players"):r.All("players").Count().ToString()):"—";
     Add(overlayRows,T(r.S("name")+"   ·   "+n+" 人   ·   "+(fresh?r.Round():"暂无名单"),13,"#ABD4FF",true));
     if(fresh&&!fleet)foreach(var p in r.All("players"))Add(overlayRows,T(Person(p)+"  "+p.S("role"),12,"White"));
   }
   if(overlayRows.Children.Count==0)Add(overlayRows,T("暂无授权服",13,"White"));
 }
}

