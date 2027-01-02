// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
using System.Runtime.InteropServices;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Row=System.Collections.Generic.Dictionary<string,object>;

// Native Windows boundary for browser verification, updates and model-driven WPF views.
partial class Workbench {
 static string Paper="#FFFFFF",Line="#E0E0E4",Danger="#C42C25";
 bool dark,checking;
 readonly List<byte[]> shots=new List<byte[]>();
 readonly Dictionary<FrameworkElement,string> links=new Dictionary<FrameworkElement,string>();
 static string Prefs=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Station1147","Native","preferences");
 static string Pref(string key){
    using(var h=SHA256.Create())return Path.Combine(Prefs,Data.Hex(h.ComputeHash(Encoding.UTF8.GetBytes(key)))+".txt");
 }
 public string read(string key){try{return File.ReadAllText(Pref(key));}catch{return "";}}
 public void store(string key,string value){Directory.CreateDirectory(Prefs);File.WriteAllText(Pref(key),value);}
 void Palette(bool useDark){
    dark=useDark;Paper=dark?"#1C1C1E":"#FFFFFF";Ink=dark?"#F5F5F7":"#1D1D1F";Muted=dark?"#B0B0B6":"#636369";
    Blue=dark?"#6FB5FF":"#0066CF";Line=dark?"#38383A":"#DFDFE3";Danger=dark?"#FF8F87":"#C42C25";
    Cloud=dark?"#101011":"#F5F5F7";Soft=dark?"#1C3553":"#E7F1FF";Background=Paint(Cloud);Foreground=Paint(Ink);
 }
 public void theme(){Palette(!dark);store("theme",dark?"dark":"light");if(desk?.root!=null)draw(desk.root,false);}
 public void copy(string text){try{Clipboard.SetText(text);message("已复制");}catch{message("剪贴板暂不可用");}}
 public void message(string text){note.Text=text;}
 public void confirm(string title,string detail,Action yes){
    if(!busy&&MessageBox.Show(this,detail,title,MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK)yes();
 }
 public void logout(){
    confirm("退出账号","下次打开需要重新登录。",()=>_=Run(async()=>{
       try{await api.Call("/workspace/logout",new{});}finally{Api.Forget();Login(false);}
    }));
 }
 public int images()=>shots.Count;
 public async void request(string path,V payload,bool images,Done success){
    if(busy){message("请求处理中，请稍候");return;}
    var body=payload?.data;
    if(images&&body is Row row){
        var copy=new Row(row);copy["screenshots"]=shots.Select(file=>Convert.ToBase64String(file)).ToArray();body=copy;
    }
    V result=null;int marker=epoch;
    await Run(async()=>result=new V(await api.Call(path,body)));
    if(result!=null&&marker==epoch)success(result);
    else if(marker==epoch&&desk!=null&&desk.root?.type=="loading"){var error=note.Text;desk.loadFailed();note.Text=error;}
 }
 public void picture(string path){
    _=Run(async()=>{
       var bytes=path.StartsWith("appeal-image/")?Convert.FromBase64String((await api.Get(path)).S("image")):await api.Binary(path,null,2097152,true);
       Picture(this,bytes);
    });
 }
 public void download(string path,V payload,string name){
    var picker=new Microsoft.Win32.SaveFileDialog{FileName=Path.GetFileName(name),OverwritePrompt=true};
    if(picker.ShowDialog(this)!=true)return;
    _=Run(async()=>{
        note.Text="正在下载 "+name;
        var bytes=await api.Binary(path,payload?.data,256*1024*1024);
        File.WriteAllBytes(picker.FileName,bytes);note.Text="已保存 "+picker.FileName;
    });
 }
 public void updates(){Check(true,api.Site.AbsoluteUri);}
 async void Check(bool manual,string site){
    if(checking)return;checking=true;
    try{
        using(var a=new Api(site)){
            var data=await a.Get("/downloads/client-update/windows");
            string version=data.S("version"),tag=data.S("tag"),name="Station-1147-"+tag+"-Windows.exe";
            if(!Version.TryParse(version,out var v)||tag!="D."+version||data.S("platform")!="windows"||data.S("url")!="/downloads/"+name)throw new IOException("更新信息无效");
            var latest=v<=new Version("6.7.0");
            if(!IsLoaded||!manual&&latest)return;
            if(latest){MessageBox.Show(this,"当前版本 D.6.7.0 已是最新版。","检查更新");return;}
            if(MessageBox.Show(this,"当前版本 D.6.7.0\n可用版本 "+tag+"\n"+data.S("notes")+"\n\n立即下载并启动新版本？","客户端更新",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            var bytes=await a.Binary(data.S("url"),null,100663296);
            using(var h=SHA256.Create())if(!string.Equals(Data.Hex(h.ComputeHash(bytes)),data.S("sha256"),StringComparison.OrdinalIgnoreCase)||bytes.Length!=Convert.ToInt32(data.Get("size")))throw new IOException("文件校验失败，已取消更新。");
            var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Station1147","Updates",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
            string file=Path.Combine(dir,name);File.WriteAllBytes(file,bytes);
            if(MessageBox.Show(this,"文件已校验并保存至 "+file+"。启动新版并退出当前窗口？","下载完成",MessageBoxButton.YesNo)==MessageBoxResult.Yes){
                Process.Start(new ProcessStartInfo(file){UseShellExecute=true});Close();
            }
        }
    }catch(Exception e){if(manual)MessageBox.Show(this,Error(e),"检查更新失败");}finally{checking=false;}
 }
 async Task<string> Verify(Api a,string purpose,Func<bool> cancelled,TextBlock status){
    var profile=await a.Get("/workspace/site-profile");
    var cfg=profile.Get("captcha") as Row;
    if(!cfg.B(purpose.StartsWith("recovery")?"login":purpose))return "";
    if(!cfg.B("ready"))throw new Exception("验证服务暂不可用。");
    byte[] bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
    string verifier=Data.Hex(bytes),id;
    using(var sha=SHA256.Create())id=Data.Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(verifier)));
    status.Text="请在系统浏览器完成人机验证，验证通过后会自动继续。";
    Process.Start(new ProcessStartInfo(new Uri(a.Site,"/native-verify.html?app=windows&purpose="+purpose+"#"+id).AbsoluteUri){UseShellExecute=true});
    for(int i=0;i<80;i++){
       await Task.Delay(1800);
       if(cancelled()||!IsLoaded){status.Text="已取消验证";return null;}
       if((await a.Get("/workspace/native/status",new{verifier})).B("ready")){
          if(cancelled())return null;
          Activate();return verifier;
       }
    }
    throw new Exception("验证已超时，请重新验证。");
 }
 void AccountForm(bool recovery,string address,int index){
    var p=Stack();var frame=Card(p,Paper,28);frame.Width=470;frame.VerticalAlignment=VerticalAlignment.Center;
    Add(p,T(recovery?"重设密码":"注册账号",24,Ink,true));
    var email=Input();var name=Input();var entry=Input();var pin=Input();var pass=new PasswordBox{Padding=new Thickness(10,8,10,8)};
    Label(p,"邮箱",email);if(!recovery)Label(p,"显示名称",name);if(!recovery&&index==1)Label(p,"服主邀请码（选填）",entry);
    string sent="",challenge="",role=new[]{"owner","member","platform"}[index];bool cancelled=false;
    Add(p,Btn("获取验证码",()=>_=Run(async()=>{
        cancelled=false;var mail=email.Text.Trim();if(mail=="")throw new Exception("请填写邮箱");
        api?.Dispose();api=new Api(address);
        var verifier=await Verify(api,recovery?"recoverySend":"sendCode",()=>cancelled,note);if(verifier==null)return;
        var result=await api.Get(recovery?"/workspace/recovery/send":"/workspace/send-code",new{role,verifier,email=mail,entry=entry.Text.Trim()});
        sent=mail;challenge=result.S("challenge");note.Text="请查收邮箱验证码。";
    })));
    Label(p,"邮箱验证码",pin);Label(p,"新密码",pass);note=Add(p,T("",13,Muted));
    Add(p,Btn(recovery?"保存新密码":"创建账号",()=>_=Run(async()=>{
        cancelled=false;var mail=email.Text.Trim();
        if(mail==""||pass.Password==""||pin.Text==""||!recovery&&sent!=mail)throw new Exception("请先获取验证码并填写完整信息");
        if(api==null)api=new Api(address);
        string verifier=await Verify(api,recovery?"recoveryReset":"signup",()=>cancelled,note);if(verifier==null)return;
        if(recovery){
            await api.Call("/workspace/recovery/reset",new{email=mail,password=pass.Password,token=pin.Text.Trim(),verifier});
            Login(false);note.Text="密码已修改，请登录。";
        }else{
            await api.Call("/workspace/signup",new{email=mail,password=pass.Password,role,verifier,challenge,code=pin.Text.Trim(),name=name.Text.Trim(),entry=entry.Text.Trim(),remember=false});
            await Home();
        }
    }),true));
    Add(p,Btn("取消验证 / 返回登录",()=>{if(busy)cancelled=true;else Login(false);}));
    Content=Scroll(frame);
 }
 static bool ActionItem(Block item)=>item.type=="button"||item.type=="danger"||item.type=="primary";
 static Border Surface(UIElement item,double pad=18,double radius=19){
    var b=Card(item,Paper,pad);b.BorderBrush=Paint(Line);b.BorderThickness=new Thickness(1);b.CornerRadius=new CornerRadius(radius);b.Margin=new Thickness(0,8,0,8);return b;
 }
 static FrameworkElement Glyph(string id,string color,double size=19){
    string key=id=="find"?"directory":id;
    string path=PortalData.pages.FirstOrDefault(x=>x[1]==key)?[4]??"M3 3H10V10H3ZM14 3H21V10H14ZM3 14H10V21H3ZM14 14H21V21H14Z";
    var canvas=new Canvas{Width=24,Height=24};
    Add(canvas,new System.Windows.Shapes.Path{Data=Geometry.Parse(path),Stroke=Paint(color),StrokeThickness=1.8,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
    return new Viewbox{Child=canvas,Width=size,Height=size,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center};
 }
 void Go(Action work){if(!busy)work();else message("正在同步，请稍候");}
 Button IconButton(string icon,string label,Action act,bool active=false){
    var b=Btn("",()=>Go(act));var p=Stack(true);Add(p,Glyph(icon,active?Blue:Ink));Add(p,T(label,14,active?Blue:Ink,true));
    b.Content=p;b.Background=Paint(active?Soft:Paper);b.Padding=new Thickness(13,6,13,6);
    System.Windows.Automation.AutomationProperties.SetName(b,label);return b;
 }
 Button Command(Block action,bool simple=false){
    bool primary=action.type=="primary";
    var b=Btn(action.title,()=>Go(action.action),primary);
    if(simple&&!primary){b.Background=Brushes.Transparent;b.Foreground=Paint(Blue);b.Padding=new Thickness(7,7,7,7);}
    if(primary)b.Background=Paint("#0066CC");
    if(action.type=="danger")b.Foreground=Paint(Danger);
    b.HorizontalAlignment=HorizontalAlignment.Left;return b;
 }
 static void Right(DockPanel panel,FrameworkElement el){DockPanel.SetDock(el,Dock.Right);Add(panel,el);}
 static Border Divider()=>new Border{Height=1,Background=Paint(Line),Margin=new Thickness(0,8,0,8)};
 static void Badge(DockPanel panel,string value){
    if(value=="")return;
    bool ok=new[]{"在线","已连接","运行正常","同步中","已启用"}.Contains(value);
    var tag=Card(T(value,12,ok?"#00845F":Blue,true),ok?"#DCF5EA":Soft,0);
    tag.VerticalAlignment=VerticalAlignment.Center;tag.Padding=new Thickness(10,2,10,2);tag.Margin=new Thickness(10,0,12,0);
    Right(panel,tag);
 }
 void Table(Panel target,Block group){
    bool live=group.title=="实时名单",bans=group.title=="封禁记录";
    var table=Stack();Add(target,Surface(table,0,15));
    var columns=live?new[]{"玩家 / UID","所在服 / 房间","阵营 / 角色","状态","快捷操作"}:
        bans?new[]{"玩家","范围","封禁理由","操作人 / 处罚时间","状态 / 到期时间","操作"}:
        new[]{"玩家 / UID","最近所在服","最近出现","警告 / 封禁","状态","操作"};
    double[] widths=live?new[]{1.25,1.3,1.1,.9,1.9}:bans?new[]{1.1,.7,1.4,1.2,1.2,1.2}:new[]{1.25,1.1,1.25,.85,.8,1.5};
    Grid RowGrid(bool heading){
       var grid=new Grid{Margin=new Thickness(19,heading?11:15,18,heading?11:15)};
       foreach(var w in widths)grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(w,GridUnitType.Star)});
       Add(table,new Border{Background=Paint(heading?Cloud:Paper),CornerRadius=new CornerRadius(14),Child=grid});return grid;
    }
    void Cell(Grid grid,int i,FrameworkElement element){
       element.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(element,i);Add(grid,element);
    }
    StackPanel Pair(string first,string second){
       var p=Stack();p.Margin=new Thickness(0,0,8,0);
       Add(p,T(first,14));if(!string.IsNullOrEmpty(second))Add(p,T(second,12,Muted));return p;
    }
    var header=RowGrid(true);for(int i=0;i<columns.Length;i++)Cell(header,i,T(columns[i],13,Muted,true));
    int n=0;
    foreach(var r in group.children){
       if(r.type!="row"||r.data==null){Render(table,r);continue;}
       Add(table,new Border{Background=Paint(Line),Height=1});
       var grid=RowGrid(false);var p=r.data;var person=new DockPanel();
       string name=p.s("nickname",p.s("uid",p.s("player","—")));
       var initial=System.Globalization.StringInfo.GetNextTextElement(name);
       var avatar=new Border{Width=32,Height=32,CornerRadius=new CornerRadius(16),Margin=new Thickness(0,0,10,0),Background=Paint(n++%2==0?"#DEF2ED":"#E7EEFA"),Child=T(initial,15,"#175C67",true)};
       ((TextBlock)avatar.Child).HorizontalAlignment=HorizontalAlignment.Center;
       Add(person,avatar);var who=Add(person,Pair(name,"UID "+p.s("uid",p.s("player"))));((TextBlock)who.Children[0]).Foreground=Paint(Blue);((TextBlock)who.Children[0]).FontWeight=FontWeights.SemiBold;
       Cell(grid,0,person);
       if(live){
          Cell(grid,1,Pair(r.key,p.s("location","位置未上报")));
          Cell(grid,2,Pair(p.s("team","—"),p.s("role","—")));
       }else if(bans){
          string Value(string key)=>r.children.FirstOrDefault(child=>child.type=="line"&&child.title==key)?.text??"—";
          Cell(grid,1,Pair(Value("范围"),""));Cell(grid,2,Pair(r.text,""));Cell(grid,3,Pair(Value("操作人"),Value("处罚时间")));
       }else{
          Cell(grid,1,Pair(p.s("server_name","—"),""));Cell(grid,2,Pair(V.time(p.s("last_seen")),""));
          Cell(grid,3,Pair(p.s("warnings","0")+" / "+p.s("bans","0"),""));
       }
       var state=Stack();var badge=new DockPanel{HorizontalAlignment=HorizontalAlignment.Left};Badge(badge,r.tag);
       Add(state,badge);if(bans)Add(state,T(p.has("expires")?V.time(p.s("expires")):"永久",12,Muted));
       Cell(grid,columns.Length-2,state);
       var bar=new WrapPanel();
       foreach(var child in r.children.Where(ActionItem)){
           var btn=Add(bar,Command(child,true));btn.Padding=new Thickness(5,6,5,6);btn.Margin=new Thickness(0,0,6,0);
       }
       if(bar.Children.Count==0)Add(bar,T("—",14,Muted));
       Cell(grid,columns.Length-1,bar);
    }
    var footer=Add(table,T(n==0?(group.text==""?"暂无记录":group.text):"本页 "+n+" 条",13,Muted));
    footer.HorizontalAlignment=HorizontalAlignment.Right;footer.Margin=new Thickness(18,7,23,15);
 }
 void Render(Panel target,Block b){
    if(b.type=="voice"){VoicePanel(target,b.data);return;}
    if(ActionItem(b)){Add(target,Command(b));return;}
    switch(b.type){
      case "columns":{
         var cols=Add(target,new Grid());
         foreach(var item in b.children){
             var pane=Stack();int i=cols.ColumnDefinitions.Count;
             cols.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(i==0?1.65:1,GridUnitType.Star)});
             Grid.SetColumn(pane,i);if(i>0)pane.Margin=new Thickness(18,0,0,0);Add(cols,pane);Render(pane,item);
         }return;
      }
      case "metrics":{
         var grid=new Grid{Margin=new Thickness(0,12,0,12)};
         if(b.action!=null){var line=new DockPanel();Right(line,IconButton("fleet","节点详情  ↗",b.action));Add(line,grid);Add(target,Surface(line,13));}else Add(target,grid);
         foreach(var item in b.children){
            int i=grid.ColumnDefinitions.Count;grid.ColumnDefinitions.Add(new ColumnDefinition());
            var cell=Stack();var frame=Add(grid,new Border{Child=cell,Padding=new Thickness(i==0?0:26,0,4,0),BorderThickness=new Thickness(i==0?0:1,0,0,0),BorderBrush=Paint(Line)});
            Grid.SetColumn(frame,i);Add(cell,T(item.title,14,Muted));Add(cell,T(item.text,26,Ink,true));
         }if(b.action==null)Add(target,Divider());return;
      }
      case "group":{
         if(!desk.editing&&(b.title=="实时名单"||b.title=="玩家目录"||b.title=="封禁记录")){Table(target,b);return;}
         var panel=Stack();Add(target,Surface(panel,21));
         var header=Add(panel,new DockPanel());Badge(header,b.tag);
         var actions=b.children.Where(ActionItem).ToList();
         if(actions.Count>0&&actions.Count<=3){
            var bar=new WrapPanel();Right(header,bar);foreach(var c in actions)Add(bar,Command(c,true));
         }
         Add(header,T(b.title,19,Ink,true));if(b.text!="")Add(panel,T(b.text,14,Muted));
         if(b.children.Count==0&&b.text=="")Add(panel,T("暂无记录",14,Muted));
         bool rowSeen=false;
         foreach(var child in b.children){
            if(ActionItem(child)&&actions.Count<=3)continue;
            if(child.type=="row"||child.type=="link"){if(rowSeen)Add(panel,Divider());rowSeen=true;}
            Render(panel,child);
         }return;
      }
      case "filter":case "actions":{
         var panel=new WrapPanel();Add(target,Surface(panel,16));
         foreach(var c in b.children.OrderBy(item=>item.key=="q"?0:1)){
             if(ActionItem(c)){var btn=Add(panel,Command(c));btn.VerticalAlignment=VerticalAlignment.Bottom;btn.Margin=new Thickness(0,4,9,5);continue;}
             var cell=Add(panel,Stack());cell.Width=c.key=="q"?Math.Max(222,Math.Min(550,(ActualWidth>0?ActualWidth:Width)-860)):c.type=="input"?207:164;cell.Margin=new Thickness(0,0,10,2);
             Render(cell,c);
         }return;
      }
      case "row":{
         var line=new DockPanel{MinHeight=52,LastChildFill=true};var inner=Stack();
         if(target==body)Add(target,Surface(line,15));else Add(target,line);
         var actions=new WrapPanel{MaxWidth=Math.Min(425,Math.Max(180,ActualWidth*.31)),VerticalAlignment=VerticalAlignment.Center};
         foreach(var c in b.children.Where(ActionItem))Add(actions,Command(c,true));
         if(actions.Children.Count>0)Right(line,actions);
         Badge(line,b.tag);if(b.icon!="")Add(line,Glyph(b.icon,Blue,23));
         Add(line,inner);Add(inner,T(b.title,15,Ink,true));if(b.text!="")Add(inner,T(b.text,13,Muted));
         foreach(var c in b.children.Where(x=>!ActionItem(x)))Render(inner,c);return;
      }
      case "line":{
         var row=Add(target,new DockPanel{Margin=new Thickness(0,3,0,3)});
         Add(row,T(b.title,13,Muted)).Width=132;
         var t=Input(b.text);t.IsReadOnly=true;t.Background=Brushes.Transparent;t.BorderThickness=new Thickness(0);t.Padding=new Thickness(0);t.MinHeight=22;t.TextWrapping=TextWrapping.Wrap;
         Add(row,t);return;
      }
      case "title":{
         var t=T("",15,"#FFFFFF",true);
         foreach(var part in b.data.all()){
            var run=new System.Windows.Documents.Run(part.s("text"));try{run.Foreground=Paint(part.s("color","#FFFFFF"));}catch{}t.Inlines.Add(run);
         }
         if(b.data.all().Length>0){var frame=Add(target,Card(t,Navy,7));frame.HorizontalAlignment=HorizontalAlignment.Left;}
         else Add(target,T("未设称号",13,Muted));return;
      }
      case "link":{
         var btn=Add(target,Btn("",()=>Go(b.action)));btn.Background=Paint(Paper);btn.Padding=new Thickness(0,4,0,4);btn.HorizontalAlignment=HorizontalAlignment.Left;
         var panel=Stack(true);btn.Content=panel;Add(panel,Glyph(b.icon,Ink));Add(panel,T(b.title,15,Ink,true));
         if(b.text!="")Add(panel,T("    "+b.text,13,Muted));Add(panel,T("   ›",16,Muted));links[btn]=b.title+" "+b.text;
         System.Windows.Automation.AutomationProperties.SetName(btn,b.title);return;
      }
      case "images":PickShots(this,(StackPanel)target,shots);return;
      case "check":{
         var c=Add(target,new CheckBox{Content=b.title,Foreground=Paint(Ink),IsChecked=b.data.b(b.key),Margin=new Thickness(0,9,0,9)});
         c.Click+=(s,e)=>{b.data.put(b.key,c.IsChecked==true);b.action?.Invoke();};return;
      }
      case "pick":{
         var keys=b.choices.keys();var c=Combo(keys.Select(k=>b.choices.s(k)).ToArray(),Array.IndexOf(keys,b.data.s(b.key)));
         Label(target,b.title,c);c.SelectionChanged+=(s,e)=>{if(c.SelectedIndex>=0){b.data.put(b.key,keys[c.SelectedIndex]);b.action?.Invoke();}};return;
      }
      case "secret":{
         var input=new PasswordBox{Padding=new Thickness(10),Password=b.data.s(b.key)};
         Label(target,b.title,input);input.PasswordChanged+=(s,e)=>b.data.put(b.key,input.Password);return;
      }
      default:{
         var input=Input(b.data.s(b.key));Label(target,b.title,input);
         if(b.type=="memo"){input.AcceptsReturn=true;input.MinHeight=106;input.TextWrapping=TextWrapping.Wrap;input.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;}
         input.TextChanged+=(s,e)=>{
             b.data.put(b.key,input.Text);
             if(b.type=="search")foreach(var entry in links)entry.Key.Visibility=V.match(entry.Value,input.Text.Trim())?Visibility.Visible:Visibility.Collapsed;
         };
         if(b.type=="search")input.Loaded+=(s,e)=>input.Focus();return;
      }
    }
 }
 StackPanel body;
 public void draw(Block view,bool reset){ReleaseAudio();
    var y=reset?0:scroll?.VerticalOffset??0;links.Clear();shots.Clear();me=(Row)desk.me.data;
    var root=new DockPanel{Background=Paint(Cloud)};var header=new DockPanel();var frame=new Border{Child=header,Background=Paint(Paper),BorderBrush=Paint(Line),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(28,10,22,10)};
    DockPanel.SetDock(frame,Dock.Top);Add(root,frame);
    Right(header,Btn("退出账号",logout));Right(header,Btn(me.S("name","当前账号"),()=>Go(()=>desk.open("sessions"))));
    var tools=new WrapPanel();Right(header,tools);
    if((ActualWidth>0?ActualWidth:Width)>=1100)Add(tools,Btn(dark?"浅色模式":"深色模式",theme));
    if(desk.allowed("live")||desk.allowed("fleet"))Add(tools,Btn("悬浮窗",ToggleOverlay)).ToolTip=toggleHint+" 显示或收起，"+passHint+" 切换穿透";
    Add(tools,IconButton("directory","快速查找",()=>desk.open("find")));
    var brand=Add(header,Stack(true));Add(brand,T("1147   │   站点 1147    ",18,Ink,true));Add(brand,IconButton("menu","全部功能",()=>desk.open("menu")));
    if(!desk.editing){
        var dock=Stack(true);var capsule=Surface(dock,6,38);capsule.HorizontalAlignment=HorizontalAlignment.Center;capsule.Margin=new Thickness(0,8,0,16);
        DockPanel.SetDock(capsule,Dock.Bottom);Add(root,capsule);
        foreach(string key in desk.dock())Add(dock,IconButton(key,desk.dockName(key),()=>desk.open(key),key==desk.page));
    }
    body=Stack();body.MaxWidth=desk.editing?940:1510;body.Margin=new Thickness(46,23,46,32);
    var title=Add(body,new DockPanel());
    if(desk.editing)Right(title,Btn("‹ 返回",()=>Go(desk.back)));
    else Right(title,Btn("刷新",()=>Go(desk.refresh)));
    Add(title,T(view.title,27,Ink,true));
    if(!desk.editing&&view.type!="loading"&&desk.page=="live"){
       var toggle=new CheckBox{Content="自动刷新",IsChecked=desk.autoRefresh,Foreground=Paint(Ink),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,16,0)};
       toggle.Click+=(s,e)=>desk.autoRefresh=toggle.IsChecked==true;
       DockPanel.SetDock(toggle,Dock.Right);title.Children.Insert(0,toggle);
       var stamp=T("名单更新于 "+DateTime.Now.ToString("HH:mm:ss"),13,Muted);DockPanel.SetDock(stamp,Dock.Right);title.Children.Insert(1,stamp);
    }
    if(view.text!="")Add(body,T(view.text,15,Muted));
    note=Add(body,T("",14,Blue));note.TextWrapping=TextWrapping.Wrap;
    foreach(var b in view.children)Render(body,b);
    if(view.children.Count==0&&view.text=="")Add(body,T("暂无记录",15,Muted));
    scroll=Add(root,Scroll(body));Content=root;scroll.ScrollToVerticalOffset(y);
 }

 // PCM is captured in memory. Both capture modes release the device on focus loss.
 sealed class Mic : IDisposable {
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct Format {public ushort format,channels;public uint rate,bytes;public ushort align,bits,extra;}
    [StructLayout(LayoutKind.Sequential)]
    struct Header {public IntPtr data;public uint length,used;public IntPtr user;public uint flags,loops;public IntPtr next,reserved;}
    [DllImport("winmm.dll")]static extern uint waveInOpen(out IntPtr h,uint device,ref Format f,IntPtr cb,IntPtr state,uint flags);
    [DllImport("winmm.dll")]static extern uint waveInPrepareHeader(IntPtr h,IntPtr header,int size);
    [DllImport("winmm.dll")]static extern uint waveInUnprepareHeader(IntPtr h,IntPtr header,int size);
    [DllImport("winmm.dll")]static extern uint waveInAddBuffer(IntPtr h,IntPtr header,int size);
    [DllImport("winmm.dll")]static extern uint waveInStart(IntPtr h);
    [DllImport("winmm.dll")]static extern uint waveInReset(IntPtr h);
    [DllImport("winmm.dll")]static extern uint waveInClose(IntPtr h);
    IntPtr handle;
    readonly List<IntPtr> headers=new List<IntPtr>();
    static readonly int size=Marshal.SizeOf(typeof(Header));
    int index;
    static void Check(uint code){if(code!=0)throw new IOException("无法录音，请检查麦克风和系统权限");}
    public Mic(){
       var f=new Format{format=1,channels=1,rate=8000,bytes=16000,align=2,bits=16};
       Check(waveInOpen(out handle,0xffffffff,ref f,IntPtr.Zero,IntPtr.Zero,0));
       try{
          for(int i=0;i<8;i++){
             var ptr=Marshal.AllocHGlobal(size+4000);headers.Add(ptr);
             Marshal.StructureToPtr(new Header{data=IntPtr.Add(ptr,size),length=4000},ptr,false);
             Check(waveInPrepareHeader(handle,ptr,size));Check(waveInAddBuffer(handle,ptr,size));
          }
          Check(waveInStart(handle));
       }catch{Dispose();throw;}
    }
    public byte[] Read(){
       if(handle==IntPtr.Zero)return null;
       var ptr=headers[index];var info=Marshal.PtrToStructure<Header>(ptr);
       if((info.flags&1)==0)return null;
       if(info.used==0||info.used>4000)throw new IOException("麦克风录音中断");
       byte[] data=new byte[info.used];Marshal.Copy(info.data,data,0,data.Length);
       Check(waveInAddBuffer(handle,ptr,size));index=(index+1)%headers.Count;return data;
    }
    public void Dispose(){
       if(handle==IntPtr.Zero)return;
       waveInReset(handle);
       foreach(var header in headers){waveInUnprepareHeader(handle,header,size);Marshal.FreeHGlobal(header);}
       waveInClose(handle);handle=IntPtr.Zero;headers.Clear();
    }
 }

 Action voiceEnd,voiceClose;
 void ReleaseAudio(){voiceClose?.Invoke();voiceEnd=null;voiceClose=null;}
 void VoicePanel(Panel parent,V context){
    var labels=context.sub("labels");
    bool closed=false,held=false,inUse=false,live=false;
    Mic mic=null;System.Media.SoundPlayer player=null;
    var status=Add(parent,T("只有安装接收插件的玩家能听到语音。每条最长 60 秒。",14,Muted));
    var bar=Add(parent,new WrapPanel());
    byte[] audio=null;string mode="";
    var preview=T("可录音或上传音频，发送前请先试听。",14,Muted);
    var channel=api;
    void End(){held=false;mic?.Dispose();mic=null;}
    void Silence(){player?.Stop();player?.Dispose();player=null;}
    voiceEnd=End;
    voiceClose=()=>{closed=true;End();Silence();};
    void Clear(){Silence();audio=null;preview.Text="请准备语音后试听";}
    void Set(string source,byte[] data){
        if(closed)return;
        Silence();mode=source;audio=data;preview.Text="待发送 · "+(audio.Length/16000.0).ToString("0.0")+" 秒";
    }
    async Task<V> Send(V body){
       if(closed||channel!=api)throw new OperationCanceledException();
       return new V(await channel.Call("voice",body.data));
    }
    bool Blocked(){
        if(closed)return true;
        if(inUse||busy){message("请先结束当前操作");return true;}return false;
    }
    V Targets()=>NativeDesk.voiceTargets(context);
    string Names(V target)=>string.Join("、",context.arr("servers").Where(s=>target.sub("servers").contains(s.s("id"))).Select(s=>s.s("name")));
    async void Status(bool stop){
        if(Blocked())return;
        await Run(async()=>{
            var result=await Send(Targets().put("action","status"));
            if(closed)return;
            status.Text=NativeDesk.voiceStatus(context,result);
            if(!stop)return;
            var list=result.arr("rows").Where(r=>r.b("active")).ToArray();
            if(list.Length==0){message("没有正在播放的广播");return;}
            foreach(var r in list){
                var name=context.arr("servers").First(s=>s.s("id")==r.s("id")).s("name");
                if(MessageBox.Show(this,"停止 "+name+" 的当前广播？","停止广播",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)continue;
                await Send(new V().put("action","stop").put("server",r.s("id")).put("job",r.s("job")));
                status.Text=name+" · 已停止";
            }
        });
    }
    async void Capture(bool broadcast){
       if(Blocked())return;
       inUse=held=true;live=broadcast;
       var target=broadcast?NativeDesk.voiceRecipients(context,"live"):Targets();string job="";
       if(target==null){inUse=held=false;message("当前范围内没有可接收的授权服，请刷新");return;}
       try{
          Silence();if(!broadcast)Clear();
          if(broadcast){
             status.Text="正在连接 · "+Names(target);
             job=(await Send(target.put("action","start").put("mode","live"))).s("job");
          }
          if(!held)return;
          mic=new Mic();status.Text=broadcast?"正在喊话，松开结束":"正在录音，再点一次结束";
          var watch=Stopwatch.StartNew();
          using(var buf=new MemoryStream()){
             int offset=0;
             while(held&&offset<480000&&watch.Elapsed.TotalSeconds<60){
                var bytes=mic.Read();
                if(bytes==null){await Task.Delay(20);continue;}
                if(broadcast)await Send(target.put("action","chunk").put("job",job).put("offset",offset).put("data",Convert.ToBase64String(bytes)));
                else buf.Write(bytes,0,bytes.Length);
                offset+=bytes.Length/2;
             }
             End();
             if(closed)return;
             if(!broadcast){
                 if(buf.Length<800)throw new IOException("录音时间过短");
                 Set("record",buf.ToArray());
             }
             status.Text=broadcast?"喊话结束，可查询播放回执":"已完成录音，可先试听";
          }
       }catch(Exception e){if(!closed)status.Text=Error(e);}
       finally{
          End();
          if(job!=""&&!closed)try{await Send(target.put("action","finish").put("data",null));}catch{status.Text="结束回执未收到，请核对状态";}
          inUse=false;
       }
    }
    async void Prepare(string source,V body){
        if(Blocked())return;
        Clear();
        await Run(async()=>{
            var result=await Send(body.put("action","prepare").put("mode",source).put("server",context.sub("server").s("id")));
            Set(source,Convert.FromBase64String(result.s("data")));
        });
    }
    Add(bar,Btn(labels.s("status"),()=>Status(false)));
    if(labels.has("pushToTalk")){
       var hold=Add(bar,Btn(labels.s("pushToTalk"),()=>{},true));
       hold.PreviewMouseLeftButtonDown+=(s,e)=>{if(!Blocked()&&hold.CaptureMouse())Capture(true);e.Handled=true;};
       hold.PreviewMouseLeftButtonUp+=(s,e)=>{hold.ReleaseMouseCapture();if(live)End();e.Handled=true;};
       hold.LostMouseCapture+=(s,e)=>{if(live)End();};
       hold.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Space&&!e.IsRepeat){Capture(true);e.Handled=true;}};
       hold.PreviewKeyUp+=(s,e)=>{if(e.Key==Key.Space&&live){End();e.Handled=true;}};
       hold.LostKeyboardFocus+=(s,e)=>{if(live)End();};
    }
    if(labels.has("recorder"))Add(bar,Btn(labels.s("recorder")+" / 结束",()=>{if(inUse&&!live)End();else Capture(false);}));
    if(labels.has("audioFile"))Add(bar,Btn(labels.s("audioFile"),()=>{
        if(Blocked())return;
        var dlg=new Microsoft.Win32.OpenFileDialog{Filter="音频文件|*.wav;*.mp3;*.m4a;*.ogg;*.aac;*.flac;*.webm"};
        if(dlg.ShowDialog(this)!=true)return;
        Clear();
        try{
           using(var input=File.OpenRead(dlg.FileName)){
              if(input.Length<=0||input.Length>2097152){message("请选择 2 MiB 以内的音频");return;}
              using(var reader=new BinaryReader(input))Prepare("file",new V().put("data",Convert.ToBase64String(reader.ReadBytes((int)input.Length))));
           }
        }catch{message("文件无法读取，请重新选择");}
    }));
    if(labels.has("speech")){
       var words=Input();words.MaxLength=180;
       Label(parent,"播报内容，最多 180 字",words);
       Add(parent,Btn(labels.s("synthesizer"),()=>{if(words.Text.Trim()==""){message("请先输入内容");return;}Prepare("speech",new V().put("text",words.Text.Trim()));}));
    }
    if(labels.has("recorder")||labels.has("audioFile")||labels.has("synthesizer")){
        Add(parent,preview);
        var actions=Add(parent,new WrapPanel());
        Add(actions,Btn(labels.s("preview"),()=>{
            if(Blocked())return;
            if(audio==null){message("请先准备语音");return;}
            try{
                Silence();var stream=new MemoryStream();
                using(var w=new BinaryWriter(stream,Encoding.ASCII,true)){
                    w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+audio.Length);w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                    w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(8000);w.Write(16000);w.Write((short)2);w.Write((short)16);
                    w.Write(Encoding.ASCII.GetBytes("data"));w.Write(audio.Length);w.Write(audio);
                }
                stream.Position=0;player=new System.Media.SoundPlayer(stream);player.Play();
            }catch{message("无法播放这段录音");}
        }));
        Add(actions,Btn(labels.s("submit"),()=>{
            if(Blocked())return;
            if(audio==null){message("请先准备语音");return;}
            Silence();var target=NativeDesk.voiceRecipients(context,mode);
            if(target==null){message("当前范围内没有可接收的授权服，请刷新");return;}
            confirm("确认广播",Names(target)+"\n未安装接收插件的玩家听不到。",async()=>await Run(async()=>{
                await Send(target.put("action","start").put("mode",mode).put("data",Convert.ToBase64String(audio)));
                status.Text="已提交，点击玩家接收情况核对播放回执。";
            }));
        },true));
    }
    if(labels.has("stop"))Add(parent,Btn(labels.s("stop"),()=>Status(true)));
 }
}
