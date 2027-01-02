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
[assembly: AssemblyVersion("6.7.0.0")]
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
   http=new HttpClient(new HttpClientHandler{CookieContainer=jar,AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate}){BaseAddress=u,Timeout=TimeSpan.FromSeconds(90),MaxResponseContentBufferSize=12*1024*1024};
   http.DefaultRequestHeaders.Add("X-Station-Workspace","1");
   http.DefaultRequestHeaders.UserAgent.ParseAdd("Station-Windows/6.7");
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
 public async Task<byte[]> Binary(string path,object payload,int limit,bool image=false){
   var url=path.StartsWith("/")?path:"/workspace/admin/"+path;
   if(!url.StartsWith("/workspace/admin/")&&!url.StartsWith("/downloads/Station-1147-")&&!url.StartsWith("/api/reviews/"))throw new IOException("无效的文件路径");
   using(var req=new HttpRequestMessage(payload==null?HttpMethod.Get:HttpMethod.Post,url)){
     if(payload!=null)req.Content=new StringContent(new JavaScriptSerializer().Serialize(payload),Encoding.UTF8,"application/json");
     using(var res=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead)){
       if(res.StatusCode==HttpStatusCode.Unauthorized)throw new Expired();
       var type=res.Content.Headers.ContentType?.MediaType??"";
       if(res.StatusCode!=HttpStatusCode.OK||type.Contains("html")||type.Contains("json")||image&&!type.StartsWith("image/")||res.Content.Headers.ContentLength>limit)
          throw new IOException("无法获取文件，请检查权限并刷新版本信息。");
       using(var source=await res.Content.ReadAsStreamAsync())using(var target=new MemoryStream()){
          byte[] buf=new byte[65536];int n;
          using(var timeout=new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(3))){
            while((n=await source.ReadAsync(buf,0,buf.Length,timeout.Token))>0){
               if(target.Length+n>limit)throw new IOException("文件过大");
               target.Write(buf,0,n);
            }
          }
          if(target.Length==0||res.Content.Headers.ContentLength.HasValue&&res.Content.Headers.ContentLength!=target.Length)throw new IOException("下载不完整");
          return target.ToArray();
       }
     }
   }
 }
}
partial class Workbench:Window,Port {
 static string Ink="#1D1D1F",Muted="#606066",Blue="#0066CF",Cloud="#F5F5F7",Navy="#202022",Soft="#E6F1FF";
 static SolidColorBrush Paint(string s)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
 static T Add<T>(Panel p,T x) where T:UIElement {p.Children.Add(x);return x;}
 static StackPanel Stack(bool row=false)=>new StackPanel{Orientation=row?Orientation.Horizontal:Orientation.Vertical};
 static TextBlock T(string s,double size=14,string color=null,bool bold=false)=>new TextBlock{Text=s,Foreground=Paint(color??Ink),FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(0,3,0,3),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
 static Border Card(UIElement x,string bg=null,double pad=17)=>new Border{Background=Paint(bg??Paper),CornerRadius=new CornerRadius(21),Padding=new Thickness(pad),Margin=new Thickness(0,0,0,12),Child=x};
 static Button Btn(string label,Action run,bool primary=false){
   var b=new Button{Content=label,Background=Paint(primary?Blue:Soft),Foreground=Paint(primary?"#FFFFFF":Ink),Padding=new Thickness(14,9,14,9),BorderThickness=new Thickness(0),Margin=new Thickness(0,3,8,3),FontWeight=FontWeights.SemiBold,Cursor=Cursors.Hand,MinHeight=34};
   var frame=new FrameworkElementFactory(typeof(Border));frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(23));frame.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Button.BackgroundProperty));frame.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Button.PaddingProperty));
   var child=new FrameworkElementFactory(typeof(ContentPresenter));child.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);child.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);frame.AppendChild(child);
   b.Template=new ControlTemplate(typeof(Button)){VisualTree=frame};
   b.MouseEnter+=(s,e)=>b.Opacity=.8;b.MouseLeave+=(s,e)=>b.Opacity=1;
   b.Click+=(s,e)=>run();return b;
 }
 static TextBox Input(string v="")=>new TextBox{Text=v,Padding=new Thickness(10,8,10,8),BorderBrush=Paint("#B8CAE2"),Foreground=Paint(Ink),Background=Paint(Paper),MinHeight=36,VerticalContentAlignment=VerticalAlignment.Center};
 // Static template shared by the sign-in form and management filters.
 static readonly ControlTemplate SelectorTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
 <ControlTemplate TargetType='ComboBox' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Grid>
   <Border x:Name='Frame' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='8'>
    <Grid>
     <TextBlock Text='{Binding SelectionBoxItem,RelativeSource={RelativeSource TemplatedParent}}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='11,6,30,6' Foreground='{TemplateBinding Foreground}'/>
     <Path Data='M0,0 L5,5 10,0' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,11,0' Stroke='{TemplateBinding Foreground}' StrokeThickness='1.4'/>
     <ToggleButton Focusable='False' IsChecked='{Binding IsDropDownOpen,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}' ClickMode='Press'>
      <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='Transparent'/></ControlTemplate></ToggleButton.Template>
     </ToggleButton>
    </Grid>
   </Border>
   <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False' Placement='Bottom'>
    <Border MinWidth='{Binding ActualWidth,RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='{TemplateBinding MaxDropDownHeight}' Padding='3' BorderThickness='1' CornerRadius='8' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'>
     <ScrollViewer CanContentScroll='True' VerticalScrollBarVisibility='Auto'><ItemsPresenter/></ScrollViewer>
    </Border>
   </Popup>
  </Grid>
  <ControlTemplate.Triggers>
   <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Frame' Property='BorderBrush' Value='#3284DE'/></Trigger>
   <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Frame' Property='Opacity' Value='.55'/></Trigger>
  </ControlTemplate.Triggers>
 </ControlTemplate>");
 static ComboBox Combo(string[] items,int i=0){
   var style=new Style(typeof(ComboBoxItem));
   style.Setters.Add(new Setter(Control.ForegroundProperty,Paint(Ink)));
   style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(9,6,9,6)));
   var highlight=new Trigger{Property=ComboBoxItem.IsHighlightedProperty,Value=true};
   highlight.Setters.Add(new Setter(Control.ForegroundProperty,Paint("#114276")));style.Triggers.Add(highlight);
   return new ComboBox{ItemsSource=items,SelectedIndex=i,Template=SelectorTemplate,ItemContainerStyle=style,Background=Paint(Paper),Foreground=Paint(Ink),BorderBrush=Paint(Line),MinHeight=36,MinWidth=120,Margin=new Thickness(0,3,8,3)};
 }
 static void Label(Panel p,string s,Control input){var t=Add(p,T(s,13,Muted));t.Margin=new Thickness(0,9,0,4);Add(p,input);}
 static ScrollViewer Scroll(UIElement x)=>new ScrollViewer{Content=x,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
 Api api;
 Row me;
 TextBlock note;
 ScrollViewer scroll;
 int epoch;
 bool busy;
 DateTime renewed;
 NativeDesk desk;
 readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(6)};
 [STAThread] public static void Main(){
   ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
   var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
   app.Run(new Workbench());
 }
 public Workbench(){
   Title="站点 1147  ·  管理中心   D.6.7.0";Width=1280;Height=850;MinWidth=820;MinHeight=570;WindowStartupLocation=WindowStartupLocation.CenterScreen;
   MaxHeight=SystemParameters.WorkArea.Height;MaxWidth=SystemParameters.WorkArea.Width;
   FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=14;UseLayoutRounding=true;Palette(read("theme")=="dark");
   Loaded+=(s,e)=>{Login(true);Check(false,Api.Last);};
   timer.Tick+=async(s,e)=>{
     if(busy||desk==null||(!IsActive&&overlay==null))return;
     if(api.Remember&&DateTime.UtcNow-renewed>TimeSpan.FromHours(1))await Run(Renew);
     if(overlay!=null)await Run(()=>UpdateOverlay());
     if(!busy&&desk!=null&&!desk.editing&&desk.autoRefresh&&IsActive&&!(Keyboard.FocusedElement is Control c&&!(c is Button))&&(desk.page=="home"||desk.page=="live"))desk.refresh();
   };
   Deactivated+=(s,e)=>voiceEnd?.Invoke();
   Closed+=(s,e)=>{ReleaseAudio();timer.Stop();Hotkeys(false);HideOverlay();api?.Dispose();};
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
 void Login(bool resume){ReleaseAudio();
   epoch++;timer.Stop();Hotkeys(false);HideOverlay();me=null;api?.Dispose();api=null;desk=null;shots.Clear();
   var grid=new Grid{Margin=new Thickness(28),MaxWidth=980,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center};
   grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(445)});
   var left=Stack();var brand=Add(grid,Card(left,Cloud,34));brand.Margin=new Thickness(0,0,0,0);
   Add(left,T("站点 1147",17,Muted,true));var h=Add(left,T("管理中心",35,Ink,true));h.Margin=new Thickness(0,62,0,8);
   Add(left,T("服务器运行状态、在线玩家和管理记录",15,Muted));var sep=Add(left,new Border{Background=Paint("#D9D9DD"),Height=1,Margin=new Thickness(0,55,0,24)});
   Add(left,T("游戏悬浮窗",17,Ink,true));Add(left,T("Ctrl + Alt + 空格   显示或收起",14,Muted));
   Add(left,T("Ctrl + Alt + P        切换鼠标穿透",14,Muted));

   var right=Stack();var box=Add(grid,Card(right,Paper,30));Grid.SetColumn(box,1);box.Margin=new Thickness(14,0,0,0);
   Add(right,T("登录工作台",24,Ink,true));
   var address=Input(Api.Last);var email=Input();var password=new PasswordBox{Padding=new Thickness(10,8,10,8),BorderBrush=Paint("#B8CAE2")};var code=Input();
   var entry=Input();entry.ToolTip="服主邀请码（选填）";entry.Visibility=Visibility.Collapsed;var role=Combo(new[]{"服主","管理成员","中心管理"});var remember=new CheckBox{Content="保持登录，连续 30 天未使用后失效",IsChecked=true,Margin=new Thickness(0,15,0,10)};
   Label(right,"中心地址",address);Label(right,"登录身份",role);role.SelectionChanged+=(s,e)=>entry.Visibility=role.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;entry.Text="";Label(right,"邮箱",email);Add(right,entry);Label(right,"密码",password);Label(right,"动态码或备用码（已启用两步验证时填写）",code);Add(right,remember);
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
       string verifier=await Verify(api,"login",()=>cancel||epoch!=version,status);
       if(cancel||verifier==null)return;
       login.IsEnabled=false;status.Text="正在核对登录身份…";
       await api.Call("/workspace/native/login",new{verifier,entry=role.SelectedIndex==1?entry.Text.Trim():"",role=new[]{"owner","member","platform"}[role.SelectedIndex],email=email.Text.Trim(),password=password.Password,otp=code.Text.Trim(),remember=api.Remember});
       password.Clear();code.Clear();api.Save();renewed=DateTime.UtcNow;await Home();
     });login.Content="登录";login.IsEnabled=true;
   },true));login.IsDefault=true;Add(right,note);
   var bar=Add(right,new WrapPanel());
   Add(bar,Btn("注册账号",()=>{if(!busy&&role.SelectedIndex!=2)AccountForm(false,address.Text,role.SelectedIndex);else status.Text="中心管理账号由站点授权";}));
   Add(bar,Btn("忘记密码",()=>{if(!busy)AccountForm(true,address.Text,role.SelectedIndex);}));
   Add(bar,Btn("检查更新",()=>Check(true,address.Text)));
   Add(left,Btn("封禁申诉与联系方式",()=>_=Run(async()=>{
      using(var a=new Api(address.Text)){
        var profile=await a.Get("/workspace/site-profile");
        MessageBox.Show(this,"请提供 UID、事发服、处罚时间和证据。可联系服主或获授权的管理员代交中心复核。\n\n"+profile.S("appealContacts")+"\n"+profile.S("supportEmail"),"申诉指引");
      }
   })));
   Content=Scroll(grid);
   if(resume)_=Run(async()=>{api=new Api(Api.Last);if(api.Restore()){status.Text="正在恢复会话…";await Renew();await Home();}});
 }

 bool Platform=>me.S("role")=="platform";
 bool Member=>me.S("role")=="member";
 async Task Home(){
   var model=await api.Get("overview");me=model;epoch++;
   desk=new NativeDesk(this,new V(me));Hotkeys(true);timer.Start();
   _=Dispatcher.BeginInvoke(new Action(()=>{if(desk!=null){draw(new Block("page","工作台","正在同步…"),true);desk.open("home");}}));
 }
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
 static string Person(Row r){string id=r.S("uid",r.S("player"));return r.S("nickname")==""?id:r.S("nickname")+"    ·    "+id;}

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
   KeyDown+=(s,e)=>{if(!busy&&desk!=null){if(e.Key==Key.F5&&!desk.editing)desk.refresh();if(e.Key==Key.Escape&&(desk.editing||desk.page!="home"))desk.back();if(e.Key==Key.K&&Keyboard.Modifiers==ModifierKeys.Control)desk.open("find");}};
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

