// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Compile alongside the native sources with /main:NativeScreens. All responses are local.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;

sealed class NativeScreens:Port {
    Workbench window;
    NativeDesk model;
    string dir;
    V identity;
    Block screen;
    int renders;
    bool compact; string current;
    readonly HashSet<string> visited=new HashSet<string>();
    static void Require(bool ok,string reason){if(!ok)throw new Exception(reason);}
    public void message(string text){throw new Exception(text);}
    public void draw(Block view,bool reset){
        screen=view;renders++;
        window.draw(view,reset);
        var visual=(FrameworkElement)window.Content;
        var size=new Size(compact?870:1240,825);visual.Measure(size);visual.Arrange(new Rect(size));visual.UpdateLayout();
        if(visual.DesiredSize.Width>size.Width+2)throw new Exception("Overflow "+view.title);
        if(dir!=null&&(current=="home"||current=="live"||current=="bans"||current=="menu")){
            var bmp=new RenderTargetBitmap((int)size.Width,825,96,96,PixelFormats.Pbgra32);
            bmp.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
            using(var output=File.Create(Path.Combine(dir,(compact?"dark-":"")+identity.s("role")+"-"+current+".png")))png.Save(output);
        }
    }
    public void request(string path,V body,bool images,Done success){
        Require(body==null,"Unexpected submission "+path);
        string route=path.Split('?')[0];
        string voice=File.ReadAllText(Path.Combine("src","Station.Voice.Classified","market","windows.json"));
        object reply;
        switch(route){
            case "overview":success(identity);return;
            case "/api/platform/overview":reply=new{servers=identity.at("servers"),totals=new{proposals=3,appeals=1}};break;
            case "v2/fleet":reply=new{rows=identity.at("servers"),nodeLatest="5.18.7",plugin=new{latest="0.9.17"},actor="demo"};break;
            case "v2/live":reply=new{servers=new[]{new{id="s1",name="北辰 01",connected=true,ttl=17000,players=new[]{new{nickname="Luna",uid="10934",session="first",team="MTF",role="Guard",location="轻收容区"}}}},permissions=new[]{"live.kick","ban.issue","warning.issue"}};break;
            case "v2/players":reply=new{rows=new[]{new{nickname="Luna",uid="10934",server_id="s1",server_name="北辰 01",status="online",last_seen="2026-12-30T06:01:40Z"}}};break;
            case "v2/players/10934":reply=new{summary=new{warnings=1,bans=0}};break;
            case "player-archive":Require(identity.b("platform")||path.Contains("server=s1"),path);reply=new{rows=new[]{new{original="测试警告"}}};break;
            case "player-directory":Require(identity.b("platform")||path.Contains("server=s1"),path);reply=new{rows=new[]{new{nickname="Luna",player="10934",game_kind="classified"}}};break;
            case "developer":reply=new {devs=new object[0],orders=new object[0],products=new object[0],submissions=new object[0]};break;
            case "market":reply=new{plugins=new[]{new{name="游戏语音广播",version="1.0.0"}},servers=new[]{new{id="s1",name="北辰 01",connected=true,installed=true}},hashes=new{windows=V.hash(voice)}};break;
            case "market/voice/s1/windows":reply=new{raw=voice,grants=new[]{"view","live","record","speech","file","stop"}};break;
            case "community":
                if(path.Contains("view=servers"))reply=identity.at("servers");
                else if(path.Contains("view=bans"))reply=new{rows=new[]{new{player="10934",nickname="Luna",id="demo",proposal_id="g",actor_name="当班管理",original="演示记录，仅用于本地预览",server_id="s1",at="2026-12-30T06:01:40Z"}}};
                else reply=new object[0];break;
            case "/api/servers/s1/identity":reply=new{members=new[]{new{uid="10934",effective_title=new[]{new{text="测试",color="#ffdd22"}}}}};break;
            case "/api/servers/s1/live":reply=new{snapshot=new{current=true,roster="[]"}};break;
            case "/api/servers/s1/rules":case "/api/servers/s1/moderation-config":case "/api/servers/s1/dispositions":
            case "ban-groups":case "sessions":case "alerts":case "/api/reviews":case "/api/appeals":reply=new object[0];break;
            case "mfa":case "site-settings":case "audit":case "game-logs":case "accounts":case "/api/platform/workspaces":case "branches":case "/api/servers/s1/penalties":reply=new{rows=new object[0]};break;
            default:throw new Exception("Unknown route "+route);
        }
        success(V.parse(new JavaScriptSerializer().Serialize(reply)));
    }
    public void picture(string path){throw new Exception(path);}
    public void download(string path,V body,string name){throw new Exception(path);}
    public void confirm(string title,string text,Action yes){throw new Exception(title);}
    public void logout(){throw new Exception();}
    public void updates(){throw new Exception();}
    public void theme(){throw new Exception();}
    public void copy(string s){throw new Exception();}
    public int images()=>0;
    public string read(string key)=>"";
    public void store(string key,string value){throw new Exception();}
    IEnumerable<Block> Items(Block b){yield return b;foreach(var child in b.children)foreach(var item in Items(child))yield return item;}
    void Click(string text){var b=Items(screen).First(x=>x.title==text&&x.action!=null);b.action();}
    void Open(string id){
        int before=renders;current=id;model.open(id);
        Require(model.page==id&&renders>before,"Not rendered "+id);visited.Add(id);
    }
    void RenderRole(string role){
        var data=new{role,platform=role=="platform",reviewer=role=="platform",name="演示管理员",workspace=new{name="北辰服务器",owns=role=="owner"},
            servers=new[]{"北辰 01","北辰 02","北辰 03"}.Select((name,i)=>new{name,id="s"+(i+1),game_kind="classified",online=true,connected=true,plugin_online=true,issued=true,last_poll="2026-12-30T06:01:40Z",plugin_version="0.9.17",process_owner="managed",node_version="5.18.7"}).ToArray(),
            granted=new[]{"live.read","live.kick","warning.issue","ban.issue","appeal.submit","audit.read","penalty.read","rule.read","proposal.submit"}};
        identity=V.parse(new JavaScriptSerializer().Serialize(data));
        model=new NativeDesk(this,identity);window.Attach(model);
        foreach(var row in PortalData.pages)if(model.allowed(row[1]))Open(row[1]);
        Open("menu");Open("find");
        if(role=="member"){
            Require(!model.allowed("fleet")&&!model.allowed("siteSettings")&&!model.allowed("team"),"Member permissions");
            Open("directory");Click("查看档案");Click("警告记录");Require(Items(screen).Any(x=>x.text.Contains("测试警告")),"Missing history");model.back();model.back();
            Open("bans");current="form";Click("提交申诉");Require(Items(screen).Any(x=>x.type=="images"),"Missing screenshot chooser");
        }
        if(role=="owner"){
            Open("market");Click("打开管理页");Require(Items(screen).Any(x=>x.type=="voice"&&x.data.sub("labels").has("audioFile")),"Voice editor missing");
            Open("fleet");Click("管理");Click("接入与更换凭据");
            Require(Items(screen).Any(x=>x.key=="mode"&&x.choices.keys().Length==3),"Missing deployment modes");
            Open("titleList");Click("编辑称号");Click("预览");
        }
    }
    [STAThread]public static int Main(string[] args){
        try{
            var t=new NativeScreens{dir=args.Length>0?args[0]:null,window=new Workbench()};
            foreach(var role in new[]{"owner","member","platform"})t.RenderRole(role);
            t.compact=true;t.window.UseDark();t.RenderRole("member");
            Require(t.visited.Count==34,"Expected 32 management pages, menu and search. Missing "+string.Join(",",PortalData.pages.Select(x=>x[1]).Except(t.visited)));
            Console.WriteLine("PASS WPF 32 pages, menu/search, three roles, archive, appeal, deployment and titles. Renders "+t.renders);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
partial class Workbench {
    public void UseDark(){Palette(true);Width=870;} public void Attach(NativeDesk value){desk=value;me=(Dictionary<string,object>)value.me.data;}
}
