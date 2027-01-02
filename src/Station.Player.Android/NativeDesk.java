// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import java.util.ArrayList;

// Platform-neutral view models. Port is implemented with Android widgets and WPF controls.
// Keep the small portable syntax here in sync with native-model.mjs and the two V adapters.
interface Done { void accept(V value); }
interface Port {
    void draw(Block root, boolean reset);
    void request(String path, V payload, boolean images, Done success);
    void download(String path, V payload, String name);
    void picture(String path);
    void confirm(String title, String detail, Runnable yes);
    void message(String text);
    void copy(String text);

    void logout();
    void updates();
    void theme();
    String read(String key);
    void store(String key, String value);
    int images();
}

final class Block {
    public String type, title, text, tag="", key="", icon="";
    public V data, choices;
    public Runnable action;
    public ArrayList<Block> children=new ArrayList<Block>();
    public Block(String kind,String heading,String subtitle){
        type=kind;title=heading;text=subtitle;
    }
    public Block add(String kind,String heading,String subtitle){
        Block item=new Block(kind,heading,subtitle);
        children.add(item);return item;
    }
    public Block group(String label){return add("group",label,"");}
    public Block row(String label,String hint){return add("row",label,hint);}
    public Block line(String label,String value){return add("line",label,value);}
    public Block badge(String label){tag=label;return this;}
    public Block button(String label,Runnable run){return button(label,"button",run);}
    public Block button(String label,String style,Runnable run){
        Block item=add(style,label,"");item.action=run;return item;
    }
    public Block field(V values,String name,String label,String kind){
        Block item=add(kind,label,"");item.data=values;item.key=name;return item;
    }
    public Block input(V values,String name,String label){return field(values,name,label,"input");}
    public Block pick(V values,String name,String label,V options){
        Block item=field(values,name,label,"pick");item.choices=options;
        if(!values.has(name)&&options.keys().length>0)values.put(name,options.keys()[0]);
        return item;
    }
    public Block check(V values,String name,String label){return field(values,name,label,"check");}
}

final class NativeDesk {
    public Port ui;
    public V me, f=new V();
    public String page="home";
    public Block root;
    public boolean editing=false,autoRefresh=true;
    private boolean reset=true;
    private int epoch=0;
    private ArrayList<Block> parents=new ArrayList<Block>();
    private static V obj(Object... pairs){
        V value=new V();
        for(int i=0;i<pairs.length;i+=2)value.put((String)pairs[i],pairs[i+1]);
        return value;
    }
    private static boolean eq(String a,String b){return a.equals(b);}
    private static boolean empty(String s){return eq(s,"");}
    private static boolean one(String value,String... keys){for(String x:keys)if(eq(value,x))return true;return false;}
    private static String esc(String v){return V.url(v);}
    private static String time(V r,String k){return V.time(r.s(k));}
    private static String person(V r){String id=r.s("uid",r.s("player",r.s("player_id")));return r.s("nickname",r.s("label",id))+(empty(id)||empty(r.s("nickname",r.s("label")))?"":"  (UID "+id+")");}
    private static String base(String id){return "/api/servers/"+esc(id)+"/";}
    private static V names(V[] rows,String key,String label){
        V options=new V();
        for(V r:rows)options.put(r.s(key),r.s(label,r.s(key)));
        return options;
    }
    private static V opts(String... pairs){
        V values=new V();for(int i=0;i<pairs.length;i+=2)values.put(pairs[i],pairs[i+1]);return values;
    }
    private static String join(V list,String key){
        String out="";for(V x:list.all())out+=(empty(out)?"":"、")+(empty(key)?x.val():x.s(key));return out;
    }
    private static V select(V values,V choices){
        V result=V.array();for(String key:choices.keys())if(values.b(key))result.add(key);return result;
    }
    private static V checks(Block target,V selected,V options){
        V values=new V();
        for(String key:options.keys()){
            values.put(key,selected.contains(key));target.check(values,key,options.s(key));
        }
        return values;
    }
    public NativeDesk(Port host,V model){ui=host;me=model;}
    public boolean owner(){return me.sub("workspace").b("owns");}
    public boolean center(){return me.b("platform");}
    public boolean reviewer(){return me.b("reviewer");}
    public boolean can(String... keys){for(String key:keys)if(me.sub("granted").contains(key))return true;return false;}
    private boolean classified(){for(V s:me.arr("servers"))if(eq(s.s("game_kind"),"classified"))return true;return false;}
    public boolean allowed(String id){
        boolean servers=me.arr("servers").length>0;
        boolean logs=center()||reviewer()||owner()||servers&&can("audit.read");
        if(one(id,"home","sessions","menu","find"))return true;
        if(one(id,"platform","accounts","siteSettings","workspaces"))return center();
        if(eq(id,"alerts"))return center()||owner()||servers&&can("audit.read");
        if(eq(id,"fleet"))return one(me.s("role"),"platform","owner");
        if(one(id,"processDesk","fileDesk"))return center()||owner();
        if(eq(id,"servers"))return me.has("workspace");
        if(eq(id,"operations"))return servers&&(owner()||can("rule.read","rule.edit","template.edit","proposal.read","proposal.submit","audit.read"));
        if(one(id,"branches","team"))return owner();
        if(one(id,"titleList","titles"))return owner()&&classified();
        if(eq(id,"gameLogs"))return center()||reviewer()||classified()&&can("audit.read");
        if(eq(id,"developer"))return center()||eq(me.s("role"),"owner");
        if(eq(id,"market"))return !center()&&classified();
        if(eq(id,"live"))return !center()&&servers&&can("live.read");
        if(eq(id,"directory"))return allowed("live")&&can("penalty.read");
        if(eq(id,"online"))return servers&&can("live.read");
        if(eq(id,"tools"))return servers&&can("penalty.read","warning.issue","ban.issue","warning.read");
        if(eq(id,"playerHistory"))return center()||reviewer()||servers&&can("penalty.read");
        if(eq(id,"bans"))return center()||owner()||servers&&can("penalty.read","appeal.submit");
        if(eq(id,"banGroups"))return owner()&&servers;
        if(eq(id,"review"))return center()||reviewer();
        if(eq(id,"appeals"))return reviewer();
        if(eq(id,"staffRank"))return center()||classified()&&(owner()||eq(me.s("role"),"member"));
        if(eq(id,"botKeys"))return owner()&&eq(me.s("role"),"owner");
        return one(id,"trace","siteAudit")&&logs;
    }
    public String label(String key){
        for(String[] row:PortalData.pages)if(eq(row[1],key))return row[2];
        return eq(key,"find")?"快速查找":"全部功能";
    }
    public String[] dock(){
        String[] links=center()?new String[]{"home","fleet","bans","appeals","accounts","alerts"}:new String[]{"home","live","bans","fleet","tools","servers","sessions"};
        String value="";int count=0;
        for(String id:links)if(allowed(id)&&count<4){value+=id+",";count++;}
        return V.split(value+"find",",");
    }
    public String dockName(String id){return opts("home","工作台","live","玩家","bans","封禁","appeals","申诉","fleet","控制台","tools","处罚","alerts","告警","accounts","账号","servers","游戏服","sessions","安全","find","查找").s(id);}
    public void open(String id){openWith(id,new V());}
    public void openWith(String id,V filters){
        if(!allowed(id)){ui.message("此身份没有访问权限");return;}
        page=id;f=filters;parents.clear();editing=false;reset=true;
        if(!one(page,"menu","find")){
            root=new Block("loading",label(page),"正在加载…");
            ui.draw(root,true);
        }
        refresh();
    }
    public void loadFailed(){
        if(root!=null&&eq(root.type,"loading")){
            root.text="加载未完成，请点刷新重试。";ui.draw(root,true);
        }
    }
    public void back(){
        if(parents.size()==0&&editing){open(page);return;}
        if(parents.size()>0){
            epoch++;root=parents.remove(parents.size()-1);editing=parents.size()>0;ui.draw(root,true);
        }else open("home");
    }
    private void present(Block block){
        if(root!=null)parents.add(root);
        epoch++;editing=true;root=block;ui.draw(root,true);
    }
    private Block detail(String title){return new Block("detail",title,"");}
    private Block start(){return new Block("page",label(page),"");}
    private void show(Block block){
        parents.clear();editing=false;root=block;ui.draw(block,reset);reset=false;
    }
    private void reload(){
        get("overview",data->{me=data;if(!allowed(page))open("home");else refresh();});
    }
    public void get(String path,Done done){
        int marker=epoch;ui.request(path,null,false,data->{if(marker==epoch)done.accept(data);});
    }
    private void post(String path,V data,Done done){int marker=epoch;ui.request(path,data,false,result->{if(marker==epoch)done.accept(result);});}
    private void saved(V data){ui.message("操作已提交");reload();}
    private void save(String path,V data){post(path,data,r->saved(r));}
    private void action(Block row,String title,String description,String path,V body){
        row.button(title,"danger",()->ui.confirm(title,description,()->save(path,body)));
    }
    private void query(Block panel,String hint){
        panel.input(f,"q",hint);
        panel.button("查询","primary",()->{f.put("offset",0);reset=true;refresh();});
        panel.button("重置",()->open(page));
    }
    private void pages(Block parent,boolean more,int step){
        int at=f.n("offset");
        if(at==0&&!more)return;
        Block line=parent.row("第 "+(1+at/step)+" 页","");
        if(at>0)line.button("上一页",()->{f.put("offset",at-step);reset=true;refresh();});
        if(more)line.button("下一页",()->{f.put("offset",at+step);reset=true;refresh();});
    }
    private Block link(Block group,String key,String text,String hint,Runnable run){
        Block r=group.add("link",text,hint);r.icon=key;r.action=run;return r;
    }
    private void menu(){
        Block screen=start();String current="";
        Block section=screen;
        screen.field(f,"q","搜索菜单、玩家或游戏服","search");
        for(String[] row:PortalData.pages){
            if(!allowed(row[1]))continue;
            if(!eq(row[0],current)){current=row[0];section=screen.group(current);}
            link(section,row[1],row[2],row[3],()->open(row[1]));
        }
        if(eq(page,"find")&&allowed("directory"))link(screen.group("玩家"),"directory","搜索玩家昵称或 UID","",()->openWith("directory",obj("q",f.s("q"))));
        Block user=screen.group(me.s("name"));
        if(me.arr("choices").length>1){
            V state=obj("id",me.sub("workspace").s("id"));
            user.pick(state,"id","管理空间",names(me.arr("choices"),"id","name"));
            user.button("切换管理空间",()->post("context",obj("context",state.s("id")),r->{page="home";f=new V();reload();}));
        }
        user.button("切换主题",()->ui.theme());
        user.button("检查更新",()->ui.updates());
        user.button("退出账号","danger",()->ui.logout());
        show(screen);
    }
    public void refresh(){
        epoch++;
        if(one(page,"menu","find")){menu();return;}
        if(one(page,"online","tools")&&!f.has("server")&&!f.b("checked")){
            f.put("checked",true);get("overview",info->{me=info;if(allowed(page))refresh();else open("home");});return;
        }
        if(eq(page,"home")){if(center())get("/api/platform/overview",r->home(r));else get("overview",r->{me=r;home(r);});return;}
        if(eq(page,"developer")){developer();return;}
        if(eq(page,"market")){market();return;}
        if(one(page,"live","directory")){players();return;}
        if(one(page,"fleet","processDesk","fileDesk","servers","platform")){fleet();return;}
        if(one(page,"bans","staffRank")){community();return;}
        if(one(page,"review","appeals","banGroups","tools","online")){governance();return;}
        if(one(page,"titles","titleList","operations","branches","team")){management();return;}
        administration();
    }

    private String status(V s){
        if(s.b("center_locked"))return "中心锁定";
        if(s.b("update_only"))return "需更新插件";
        if(s.b("maintenance"))return "维护中";
        if(!s.b("online")&&!s.b("recent")&&!s.b("connected"))return s.has("last_poll")?"节点失联":"待接入";
        if(eq(s.s("process_status"),"stopped"))return "计划停服";
        if(!s.b("plugin_online"))return "插件未连接";
        if(eq(s.s("round_state"),"unavailable"))return "游戏启动中";
        return "运行正常";
    }
    private String pref(){return "quick-"+me.s("actor")+"-"+me.sub("workspace").s("id")+"-"+me.s("role");}
    private V quick(){
        String custom=ui.read(pref());
        if(empty(custom))custom=center()?"fleet,alerts,review,appeals,accounts,siteSettings":"live,bans,fleet,directory,staffRank,tools,servers,sessions";
        V ids=V.array();for(String id:V.split(custom,","))if(allowed(id)&&ids.all().length<6)ids.add(id);return ids;
    }
    private void customize(){
        Block view=detail("自定义快速访问");
        V choices=new V();for(String[] row:PortalData.pages)if(allowed(row[1])&&!eq(row[1],"home"))choices.put(row[1],row[2]);
        V picked=checks(view.group("选择 1 至 6 个常用功能"),quick(),choices);
        view.button("保存","primary",()->{
            V selected=select(picked,choices);int size=selected.all().length;
            if(size==0||size>6){ui.message("请选择 1 至 6 项");return;}
            ui.store(pref(),join(selected,"").replace("、",","));open("home");
        });
        view.button("恢复默认",()->{ui.store(pref(),"");open("home");});
        present(view);
    }
    private void home(V model){
        Block view=start();
        view.title=me.sub("workspace").s("name",center()?"站点中心":me.s("name","工作台"));
        V[] servers=model.arr("servers");int online=0,bad=0;
        for(V s:servers){if(s.b("online"))online++;if(!one(status(s),"运行正常","计划停服"))bad++;}
        view.text=servers.length==0?"暂无授权逻辑服":bad>0?bad+" 台逻辑服需要检查":"当前没有待检查的节点";
        Block metrics=view.add("metrics","","");
        metrics.line(center()?"纳管逻辑服":"逻辑服",""+servers.length);
        if(center()){
            metrics.line("需检查节点",""+bad);
            metrics.line("待审核提案",model.sub("totals").s("proposals","0"));
            metrics.line("待处理申诉",model.sub("totals").s("appeals","0"));
        }else{
            metrics.line("在线节点",""+online);
            if(owner())metrics.line("成员",""+me.arr("members").length);
            else metrics.line("已授权",""+me.arr("granted").length);
        }
        Block columns=view.add("columns","","");
        Block main=columns.group(bad>0?"待检查 · "+bad:"服务器状态");
        String more=center()?"platform":allowed("servers")?"servers":"fleet";
        if(allowed(more))main.button("查看全部",()->open(more));
        int count=0;
        for(V s:servers){
            if(bad>0&&one(status(s),"运行正常","计划停服"))continue;
            if(count++>=5)break;
            Block r=main.row(s.s("name"),"最近心跳    "+time(s,"last_poll")).badge(status(s));r.icon="fleet";
            r.button("连接详情",()->connection(s));
            if(allowed("fleet"))r.button("控制台",()->openWith("fleet",obj("server",s.s("id"))));
        }
        if(servers.length==0&&owner())main.button("接入第一台游戏服","primary",()->enroll(false));
        if(!me.has("workspace")&&eq(me.s("role"),"member"))main.button("选择管理范围",()->open("menu"));
        Block shortcuts=columns.group("快速访问");
        shortcuts.button("自定义",()->customize());
        for(V id:quick().all())link(shortcuts,id.val(),label(id.val()),"",()->open(id.val()));
        Block extra=view.group("更多管理工具");
        for(String id:new String[]{"team","online","operations","alerts","review","appeals","siteAudit","sessions"})
            if(allowed(id)&&!quick().contains(id))extra.button(label(id),()->open(id));
        if(center()){
            get("audit",data->{
                Block recent=view.group("最近操作");int limit=0;
                for(V row:data.arr("rows")){if(limit++==5)break;recent.row(row.s("actor_name",row.s("actor")),time(row,"at")+"  ·  "+row.s("operation"));}
                show(view);
            });
        }else show(view);
    }
    private V scopes(boolean onlyClassified,boolean all){
        V choices=all?opts("","全部授权服"):new V();
        for(int rank=0;rank<3;rank++)for(V s:me.arr("servers")){
            if(onlyClassified&&!eq(s.s("game_kind"),"classified"))continue;
            int health=s.b("plugin_online")?0:s.b("online")?1:2;
            if(health==rank)choices.put(s.s("id"),s.s("name")+(health==0||!s.has("plugin_online")?"":health==1?" · 游戏未就绪":" · 离线"));
        }
        return choices;
    }
    private String params(String... keys){
        String out="";for(String k:keys)if(!empty(f.s(k)))out+=(empty(out)?"":"&")+k+"="+esc(f.s(k));return out;
    }
    private boolean matches(String text){return V.match(text,f.s("q").trim());}
    private boolean chosen(String key,String value){return empty(f.s(key))||eq(f.s(key),value);}
    private void players(){
        Block view=start();boolean live=eq(page,"live");
        Block filter=new Block("filter","","");
        filter.pick(f,"server","逻辑服",scopes(!live,true)).action=()->{f.put("offset",0);refresh();};
        if(!live){
            view.children.add(filter);
            filter.pick(f,"status","在线状态",opts("","全部状态","online","在线","offline","离线","unknown","未知"));
            filter.pick(f,"penalty","处罚记录",opts("","全部记录","clean","无有效处罚","warning","有有效警告","ban","封禁中"));
            query(filter,"昵称、曾用名或 UID");
            get("v2/players?"+params("q","server","status","penalty","offset"),data->{
                Block table=view.group("玩家目录");
                if(data.arr("rows").length==0)table.text="当前筛选下没有玩家";
                for(V p:data.arr("rows")){
                    Block row=table.row(person(p),p.s("server_name")+"  ·  最近出现 "+time(p,"last_seen")).badge(eq(p.s("status"),"online")?"在线":eq(p.s("status"),"offline")?"离线":"状态未知");
                    row.data=p;row.line("警告 / 封禁",p.s("warnings","0")+" / "+p.s("bans","0"));
                    row.button("查看档案",()->profile(p));row.button("复制 UID",()->ui.copy(p.s("uid")));
                }
                pages(view,data.b("more"),25);show(view);
            });return;
        }
        long startTime=V.clock();
        get("v2/live",model->{
            V teams=opts("","全部阵营");
            int total=0,linked=0,valid=0;
            for(V s:model.arr("servers")){
                if(s.b("connected"))linked++;
                if(s.n("ttl")<=0)continue;
                valid++;total+=s.arr("players").length;
                for(V p:s.arr("players"))if(!empty(p.s("team")))teams.put(p.s("team"),p.s("team"));
            }
            filter.pick(f,"team","阵营",teams);
            filter.pick(f,"status","玩家状态",opts("","全部状态","normal","在线","protected","管理保护","ambiguous","多会话"));
            query(filter,"搜索昵称或完整 UID");
            Block m=view.add("metrics","","");
            m.line("在线玩家",""+total);m.line("节点已连接",linked+" / "+model.arr("servers").length);
            m.line("有效名单",valid+" / "+model.arr("servers").length);
            m.action=()->{
                Block nodes=detail("节点详情");
                for(V s:model.arr("servers"))nodes.row(s.s("name"),"名单更新  "+time(s,"seen")+" · "+s.arr("players").length+" 人").badge(s.n("ttl")>0?"有效":s.b("connected")?"等待名单":"离线");
                present(nodes);
            };
            view.children.add(filter);
            Block table=view.group("实时名单");
            int pos=0;
            for(V server:model.arr("servers")){
                if(server.n("ttl")<=0||!chosen("server",server.s("id")))continue;
                for(V p:server.arr("players")){
                    String status=p.b("isProtected")?"protected":p.b("ambiguous")?"ambiguous":"normal";
                    if(!chosen("status",status)||!chosen("team",p.s("team"))||!matches(person(p)))continue;
                    if(pos++<f.n("offset")||pos>f.n("offset")+20)continue;
                    Block r=table.row(person(p),server.s("name")+"  ·  "+p.s("location","位置未上报")).badge(p.b("isProtected")?"管理保护":p.b("ambiguous")?"多会话":"在线");
                    r.data=p;r.key=server.s("name");r.line("阵营 / 角色",p.s("team","—")+"  /  "+p.s("role","—"));
                    r.button("档案",()->profile(p.put("server_id",server.s("id"))));
                    r.button("复制 UID",()->ui.copy(p.s("uid")));
                    if(!eq(status,"normal")||empty(p.s("session")))continue;
                    for(String op:new String[]{"warning","kick","ban"})if(model.sub("permissions").contains(eq(op,"kick")?"live.kick":op+".issue"))
                        r.button(opName(op),eq(op,"warning")?"button":"danger",()->moderate(server,p,op,model.s("actor"),startTime+server.n("ttl")));
                }
            }
            if(pos==0)table.text=valid==0?"暂无有效名单":"当前筛选下没有玩家";
            pages(view,pos>f.n("offset")+20,20);
            if(allowed("online"))view.button("传送、广播与指令回执",()->open("online"));
            show(view);
        });
    }
    private String archiveScope(String game,String preferred){
        if(center()||reviewer())return empty(game)?"":"game="+esc(game);
        String first="";
        for(V s:me.arr("servers")){
            if(!eq(s.s("game_kind"),game))continue;
            if(eq(s.s("id"),preferred))return "server="+esc(preferred);
            if(empty(first))first=s.s("id");
        }
        return empty(first)?"":"server="+esc(first);
    }
    private void profile(V p){
        String uid=p.s("uid",p.s("player"));Block view=detail(person(p));
        view.button("复制 UID",()->ui.copy(uid));
        if(!can("penalty.read")){view.line("所在服",p.s("server_name","—"));present(view);return;}
        String path="v2/players/"+esc(uid);
        String scope=archiveScope("classified",f.s("server",p.s("server_id")));
        get(path,data->{
            V summary=data.sub("summary");
            Block metrics=view.add("metrics","","");
            metrics.line("警告",summary.s("warnings","0"));metrics.line("封禁",summary.s("bans","0"));
            view.line("首次出现",time(summary,"first_seen"));view.line("最近出现",time(summary,"last_seen"));
            if(data.arr("aliases").length>0)view.line("历史昵称",join(data.sub("aliases"),"nickname"));
            for(V s:data.arr("local"))view.line(s.s("name"),s.s("warnings")+" 次有效警告");
            V tabs=opts("sessions","进出服","warning","警告记录","ban","封禁记录");
            if(can("audit.read"))tabs.put("events","游戏事件").put("actions","管理操作");
            if(owner())tabs.put("titles","身份头衔");
            if(can("rule.read","rule.edit"))tabs.put("effects","自动处置");
            for(String k:tabs.keys())view.button(tabs.s(k),()->history(uid,k,0,tabs.s(k),scope,""));
            present(view);
        });
    }
    private void history(String uid,String kind,int offset,String title,String scope,String cursor){
        boolean penalty=one(kind,"warning","ban");
        if(penalty&&empty(scope)){ui.message("当前没有可查看该游戏档案的授权服");return;}
        String path=penalty?"player-archive?"+scope+"&kind="+kind+"&player="+esc(uid)+cursor:"v2/players/"+esc(uid)+"?section="+kind+"&offset="+offset;
        get(path,data->{
            Block view=detail(title);Block table=view.group("UID "+uid);
            for(V r:data.arr("rows")){
                if(penalty||eq(kind,"sessions"))table.row(r.s("server",r.s("server_name")),eq(kind,"sessions")?time(r,"entered")+" — "+(r.b("current")?"在线":time(r,"exited")):time(r,"at")+"  "+r.s("original"));
                else event(table,r);
            }
            V next=data.sub("next");
            if(penalty&&next.has("id"))view.button("下一页",()->history(uid,kind,0,title,scope,"&beforeAt="+esc(next.s("at"))+"&beforeId="+esc(next.s("id"))));
            else if(!penalty&&data.b("more"))view.button("下一页",()->history(uid,kind,offset+data.arr("rows").length,title,scope,""));
            present(view);
        });
    }
    private String opName(String kind){return eq(kind,"ban")?"封禁":eq(kind,"kick")?"踢出":"警告";}
    private void moderate(V server,V player,String kind,String actor,long expires){
        if(expires>0&&V.clock()>=expires){ui.message("名单已过期，请刷新");return;}
        String path=base(server.s("id"));
        if(eq(kind,"kick")){penaltyForm(server,player,kind,actor,expires,new V(),new V());return;}
        get(path+"templates",templates->{
            if(eq(kind,"ban"))get(path+"ban-scope",range->penaltyForm(server,player,kind,actor,expires,templates,range));
            else penaltyForm(server,player,kind,actor,expires,templates,new V());
        });
    }
    private void penaltyForm(V server,V player,String kind,String actor,long expires,V templates,V scope){
        String label=opName(kind);Block view=detail(label+" · "+server.s("name"));
        Block form=view.group(person(player));
        V body=obj("requestId",V.id(),"kind",kind,"expectedActor",actor,"player",player.s("uid"));
        if(expires>0)body.put("boot",server.at("boot")).put("session",player.at("session"));
        else form.input(body,"player","玩家 UID 或游戏账号");
        boolean kick=eq(kind,"kick");
        V options=opts("","手动输入");
        V choice=new V();
        for(V t:templates.all())if(one(t.s("kind"),kind,"both"))options.put(t.s("id"),t.s("tag")+" · "+t.s("body"));
        if(options.keys().length>1)form.pick(choice,"id","理由模板",options);
        form.field(body,kick?"message":"original",label+"原因","memo");
        if(!kick)form.input(body,"duration","时长，如 30m、1d 或永久");
        if(eq(kind,"ban")){
            body.put("branchStamp",scope.s("branchStamp"));
            form.line("分服同步范围",scope.arr("branches").length==0?server.s("name"):join(scope.sub("branches"),""));
            if(scope.sub("scope").b("issue")&&can("ban.sync"))form.check(choice,"sync","同步到合作服");
        }
        view.button("确认"+label,"danger",()->{
            if(expires>0&&V.clock()>=expires){ui.message("名单已过期，请重新选择玩家");return;}
            if(!empty(choice.s("id")))for(V t:templates.all())if(eq(t.s("id"),choice.s("id")))body.put("templateId",t.at("id")).put("templateVersion",t.at("version")).put("original",t.at("body"));
            if(choice.b("sync"))body.put("cooperation",scope.at("scope"));
            if(empty(body.s("player"))||empty(body.s(kick?"message":"original"))||!kick&&empty(body.s("duration"))){ui.message("请填写目标、原因和时长");return;}
            ui.confirm(label+" · "+body.s("player"),server.s("name")+"  "+body.s(kick?"message":"original")+"  "+body.s("duration"),()->save(base(server.s("id"))+(kick?"live":"penalties"),body));
        });present(view);
    }

    private boolean serverFilter(Block view,V options){
        if(options.keys().length==0){view.text="暂无可用的逻辑服";show(view);return false;}
        Block scope=view.add("filter","","");
        scope.pick(f,"server","逻辑服",options).action=()->{f.put("offset",0);reset=true;refresh();};
        return true;
    }
    private void reason(String title,String text,String path,V args){
        Block screen=detail(title);screen.text=text;
        screen.field(args,"reason","原因或处理意见","memo");
        screen.button("确认"+title,"danger",()->{
            if(empty(args.s("reason").trim())){ui.message("请填写原因");return;}
            ui.confirm(title,text,()->save(path,args));
        });present(screen);
    }
    private void community(){
        boolean rank=eq(page,"staffRank");
        get("community?view=servers&for="+(rank?"staffRank":"bans"),choices->{
            Block view=start();V list=new V(),groups=new V();
            for(V r:choices.all()){
                if(rank&&!eq(r.s("game_kind"),"classified"))continue;
                list.put(r.s("id"),r.s("name"));
                if(!rank&&r.has("branch_id"))groups.put("branch:"+r.s("branch_id"),"分服组 · "+r.s("branch_name"));
            }
            for(String id:list.keys())groups.put(id,list.s(id));
            if(!serverFilter(view,groups))return;
            Block bar=view.add("filter","","");
            String scope=f.s("server");
            String param=scope.startsWith("branch:")?"branch="+esc(scope.substring(7)):"server="+esc(scope);
            if(rank){
                bar.pick(f,"days","统计周期",opts("7","近 7 天","1","近 1 天","30","近 30 天")).action=()->refresh();
                get("community?view=rank&"+param+"&days="+f.s("days"),data->{
                    Block table=view.group("管理在线时长");int pos=0;
                    for(V r:data.all()){
                        int seconds=r.n("seconds");
                        table.row((++pos)+"    "+r.s("label",r.s("nickname",r.s("uid"))),"UID "+r.s("uid")).badge(seconds/3600+" 小时 "+seconds%3600/60+" 分");
                    }
                    show(view);
                });return;
            }
            bar.pick(f,"status","封禁状态",opts("","全部","active","有效","expired","已到期","revoked","已解除"));
            query(bar,"UID、昵称、理由或操作人");
            Block actions=view.add("actions","","");
            if(can("ban.issue")&&!scope.startsWith("branch:"))actions.button("新增封禁","primary",()->moderate(obj("id",scope,"name",groups.s(scope)),new V(),"ban",me.s("actor"),0));
            if(can("proposal.submit"))actions.button("提交全局封禁",()->propose(list));
            if(center())actions.button("新增全局封禁","primary",()->direct());
            if(owner()||can("appeal.submit"))actions.button("申诉记录",()->get("ban-appeals",reply->tickets(reply,false)));
            get("community?view=bans&"+param+"&"+params("q","status")+"&page="+f.n("offset"),data->{
                Block table=view.group("封禁记录");
                for(V r:data.arr("rows")){
                    String state=r.has("revoked")?"已解除":V.past(r.s("expires"))?"已到期":"有效";
                    Block row=table.row(person(r),r.s("original")).badge(state);
                    row.data=r;row.line("范围",r.has("proposal_id")?"全局":r.has("ban_group_id")?"服务器组":r.has("branch_batch")?"分服组":"本服");
                    row.line("操作人",r.s("actor_name"));row.line("处罚时间",time(r,"at"));row.line("到期时间",r.has("expires")?time(r,"expires"):"永久");
                    if(r.arr("records").length>1){
                        row.button("选择批次",()->{
                            Block batches=detail(person(r));
                            for(V rec:r.arr("records"))banActions(batches.group(time(rec,"at")),r,rec.s("id"),rec.s("server"),eq(state,"有效"));
                            present(batches);
                        });
                    }else{
                        V record=r.arr("records").length==1?r.arr("records")[0]:r;
                        banActions(row,r,record.s("id"),record.s("server",r.s("server_id",scope)),eq(state,"有效"));
                    }
                }
                pages(view,data.b("more"),1);show(view);
            });
        });
    }
    private void banActions(Block row,V record,String id,String server,boolean active){
        boolean global=record.has("proposal_id");
        if(active&&global){
            if(owner()||can("appeal.submit"))row.button("提交申诉",()->appeal(id,server,person(record),false));
            if(reviewer())row.button("登记申诉",()->appeal(id,server,person(record),true));
            if(reviewer()||center())row.button("查看全局封禁",()->review(record.s("proposal_id")));
        }
        if(active&&!global&&!record.has("ban_group_id")){
            if(can("proposal.submit"))row.button("提交全局封禁",()->proposal(server,id,person(record),null));
            if(can("ban.revoke")||center())row.button("解封",()->{
                V body=obj("penaltyId",id,"player",record.s("player"));
                if(center())body.put("action","ban.revoke").put("server",server);
                reason("解封",person(record)+(record.has("branch_batch")?" · 同步解除本批次分服副本":""),center()?"community":base(server)+"revoke",body);
            });
        }
        if(center())row.button("删除误判记录","danger",()->reason("删除误判记录",person(record)+"  "+record.s("original"),"penalty-remove",obj("penaltyId",id,"player",record.s("player"))));
    }
    private void appeal(String id,String server,String who,boolean register){
        Block view=detail(register?"登记申诉":"提交申诉");view.text=who;
        V body=obj("requestId",V.id(),"penaltyId",id);
        if(register)view.input(body,"source","来源渠道");else body.put("server",server);
        view.field(body,"body","申诉理由","memo");view.add("images","添加截图","最多 10 张");
        view.button("提交中心复核","primary",()->{
            if(empty(body.s("body").trim())||register&&empty(body.s("source").trim())){ui.message("请补全申诉信息");return;}
            ui.confirm("提交中心复核",who+" · "+ui.images()+" 张截图",()->ui.request(register?"/api/appeals":"ban-appeal",body,true,r->saved(r)));
        });present(view);
    }
    private void propose(V choices){
        Block view=detail("提交全局封禁");
        for(String id:choices.keys())link(view,"bans",choices.s(id),"选择有效本服封禁",()->get(base(id)+"proposal-candidates",data->{
            Block list=detail(choices.s(id));Block table=list.group("可提交的封禁");
            for(V ban:data.all())table.row(person(ban),time(ban,"at")+"  "+ban.s("original")).button("提交全局封禁",()->proposal(id,ban.s("id"),person(ban),null));
            present(list);
        }));present(view);
    }
    private void direct(){get("/api/platform/global-bans/sources",data->proposal("","","",names(data.all(),"id","name")));}
    private void proposal(String server,String ban,String who,V sources){
        boolean direct=sources!=null;
        Block view=detail(direct?"新增全局封禁":"提交全局封禁");
        V body=obj("requestId",V.id()),choice=new V();
        if(direct){
            view.text="中心直接封禁，同游戏全部服生效。";
            view.pick(body,"serverId","事发服",sources);view.input(body,"player","玩家 UID 或游戏账号");
        }else{body.put("localBanId",ban);view.text=who;}
        view.field(choice,"days","封禁天数","number");
        view.check(choice,"permanent","永久封禁");
        view.field(body,"description",direct?"封禁理由":"申请理由","memo");
        view.add("images","证据截图","请添加 1 至 10 张截图");
        view.button(direct?"确认全局封禁":"提交中心审核",direct?"danger":"primary",()->{
            int days=V.number(choice.s("days"));
            if(!choice.b("permanent")&&(days<1||days>3650)||direct&&(empty(body.s("player"))||empty(body.s("serverId")))||empty(body.s("description").trim())||ui.images()<1){ui.message("请补全玩家、理由、期限和截图");return;}
            if(choice.b("permanent"))body.put("seconds",null);else body.put("seconds",days*86400);
            ui.confirm(view.title,body.s("player",who)+"  "+(choice.b("permanent")?"永久":days+" 天")+" · "+ui.images()+" 张截图",()->ui.request(direct?"/api/platform/global-bans":base(server)+"proposals",body,true,r->saved(r)));
        });present(view);
    }
    private void governance(){
        Block view=start();
        if(eq(page,"review")){
            Block reviewBar=view.add("filter","","");
            reviewBar.pick(f,"status","审核状态",opts("","全部","Pending","待审核","Approved","已批准","Rejected","已驳回"));query(reviewBar,"昵称、UID、来源服或提交人");
            if(center())view.button("新增全局封禁","primary",()->direct());
            get("/api/reviews?"+params("q","status"),data->{
                Block table=view.group("全局封禁提案");
                for(V r:data.all())table.row(person(r),time(r,"created")+"  ·  "+r.s("description")).badge(r.s("status")).button("查看提案",()->review(r.s("id")));
                show(view);
            });return;
        }
        if(eq(page,"appeals")){get("/api/appeals",data->tickets(data,true));return;}
        if(eq(page,"banGroups")){banGroups();return;}
        boolean online=eq(page,"online");
        V options=scopes(online,false);
        if(!serverFilter(view,options))return;
        String id=f.s("server");V server=obj("id",id,"name",options.s(id));
        String path=base(id);
        if(online){if(allowed("market"))view.button("语音广播",()->open("market"));commands(view,path);return;}
        Block bar=view.add("filter","","");V kinds=new V();
        if(can("penalty.read"))kinds.put("penalties","处罚记录");
        if(can("warning.read"))kinds.put("warnings","警告记录");
        if(can("warning.issue"))view.button("新增警告",()->moderate(server,new V(),"warning",me.s("actor"),0));
        if(can("ban.issue"))view.button("新增封禁",()->moderate(server,new V(),"ban",me.s("actor"),0));
        if(kinds.keys().length==0){show(view);return;}
        bar.pick(f,"kind","记录类型",kinds);bar.input(f,"q","玩家 UID 或昵称");bar.pick(f,"status","处罚状态",opts("","全部","active","有效","expired","已过期","revoked","已解除"));bar.button("查询","primary",()->{f.put("beforeAt","").put("beforeId","");refresh();});
        get(path+f.s("kind")+"?browse=1&"+params("q","status","beforeAt","beforeId"),data->{
            Block records=view.group(kinds.s(f.s("kind")));
            for(V p:rows(data).all()){
                Block r=records.row(person(p),p.s("original")+"  ·  "+time(p,"at")).badge(p.s("kind"));
                if(!p.has("revoked")&&can(eq(p.s("kind"),"ban")?"ban.revoke":"warning.revoke"))r.button("撤销",()->reason("撤销处罚",person(p),path+"revoke",obj("penaltyId",p.s("id"),"player",p.s("player"))));
            }
            V next=data.sub("next");if(next.has("id"))view.button("下一页",()->{f.put("beforeAt",next.s("at")).put("beforeId",next.s("id"));refresh();});
            show(view);
        });
    }
    private void tickets(V data,boolean admin){
        Block view=admin?start():detail("申诉记录");
        if(admin){
            Block bar=view.add("filter","","");bar.input(f,"q","昵称或 UID");
            bar.button("查找全局封禁并登记申诉",()->get("/api/reviews?activeBan=1&q="+esc(f.s("q")),matches->{
                Block list=detail("选择要申诉的全局封禁");Block table=list.group("有效封禁");
                for(V match:matches.all())table.row(person(match),match.s("description")).button("登记申诉",()->appeal(match.s("ban_id"),"",person(match),true));
                present(list);
            }));
        }
        for(String section:new String[]{"pending","resolved"}){
            Block group=view.group(eq(section,"pending")?"待复核":"已处理");
            for(V r:data.all()){
                if(eq(section,"pending")!=eq(r.s("status"),"pending"))continue;
                Block ticket=group.row(person(r),time(r,"created")+" · "+r.s("source"));
                ticket.line("申诉内容",r.s("body"));ticket.line("原处罚",r.s("original"));
                if(!empty(r.s("decision")))ticket.line("复核意见",r.s("decision"));
                for(int i=0;i<r.n("image_count");i++){int index=i;ticket.button("截图 "+(i+1),()->ui.picture("appeal-image/"+r.s("id")+"/"+index));}
                if(!admin||!eq(section,"pending"))continue;
                if(r.b("conflicted")){ticket.line("复核","需由其他审核员处理");continue;}
                for(String outcome:new String[]{"uphold","revoke"}){
                    if(eq(outcome,"revoke")&&(!r.has("proposal_id")||r.has("revoked")))continue;
                    String label=eq(outcome,"revoke")?"改判并解封":"维持原处罚";
                    ticket.button(label,()->reason(label,person(r),"/api/appeals/decision",obj("appealId",r.s("id"),"outcome",outcome)));
                }
            }
        }
        if(admin)show(view);else present(view);
    }
    private void review(String id){
        String path="/api/reviews/"+esc(id);
        get(path,r->{
            Block view=detail(person(r));
            Block info=view.group(r.s("server_name"));info.line("提交人",r.s("submitter_name"));
            info.line("申请理由",r.s("description"));info.line("审核意见",r.s("reason","—"));info.line("处罚时长",r.has("suggested_seconds")?r.s("suggested_seconds")+" 秒":"永久");
            if(!r.has("evidence_removed_at"))for(int i=0;i<r.n("evidence_count");i++){int index=i;info.button("查看证据 "+(i+1),()->ui.picture(path+"/evidence?index="+index));}
            if(eq(r.s("status"),"Pending")&&reviewer()){
                if(r.b("own")||!r.b("mine")&&!empty(r.s("handler")))info.line("处理人",r.s("handler","请其他审核员复核"));
                else{
                    info.button(r.b("mine")?"释放提案":"领取提案",()->post(path+"/claim",obj("action",r.b("mine")?"release":"claim"),result->{back();review(id);}));
                    V form=obj("proposalId",id,"original",r.s("description"),"seconds",r.at("suggested_seconds"),"custom","");
                    view.field(form,"reason","审核意见","memo");view.field(form,"original","最终封禁理由","memo");view.field(form,"custom","本次封禁提示（可选）","memo");
                    V duration=obj("permanent",!r.has("suggested_seconds"),"seconds",r.s("suggested_seconds"));
                    view.check(duration,"permanent","永久封禁");view.field(duration,"seconds","封禁时长（秒）","number");
                    for(String action:new String[]{"reject","approve"}){
                        String label=eq(action,"approve")?"批准并封禁":"驳回提案";
                        view.button(label,"danger",()->{
                            if(eq(action,"approve")&&!duration.b("permanent")&&duration.n("seconds")<=0){ui.message("请填写有效的封禁时长");return;}
                            form.put("seconds",duration.b("permanent")?null:(Object)duration.n("seconds"));
                            ui.confirm(label,person(r)+" · "+form.s("original")+" · "+form.s("seconds","永久"),()->save("/api/reviews/decision",form.put("action",action)));
                        });
                    }
                }
            }
            if(r.has("ban_id")&&!r.has("revoked")&&reviewer()){
                view.button("解除全局封禁","danger",()->reason("解除全局封禁",person(r),"/api/reviews/revoke",obj("banId",r.s("ban_id"))));
                view.button("登记申诉",()->appeal(r.s("ban_id"),"",person(r),true));
            }
            present(view);
        });
    }

    private V rows(V data){return data.has("rows")?data.sub("rows"):data;}
    private void commands(Block view,String path){
        get(path+"live",data->{
            V snap=data.sub("snapshot");
            if(snap.b("current")&&can("live.broadcast")){
                V b=obj("kind","broadcast","requestId",V.id());
                Block form=view.group("全服广播");form.field(b,"message","广播内容","memo");
                form.button("发送广播","primary",()->ui.confirm("发送广播",b.s("message"),()->save(path+"live",b)));
            }
            Block roster=view.group("在线玩家");
            if(!snap.b("current"))roster.text="等待游戏服上报最新名单";
            else{
                V list=V.parse(snap.s("roster")),locations=V.parse(snap.s("locations"));
                for(V r:list.all()){
                    String name=r.s("Name",r.s("Identity"));
                    Block row=roster.row(name,r.s("Location"));
                    if(r.b("Protected")&&!owner()&&!can("member.override")){row.badge("管理保护");continue;}
                    if(can("live.teleport"))row.button("传送",()->{
                        Block form=detail("传送 · "+name);
                        V targets=new V();
                        for(V t:list.all())if(!eq(t.s("Session"),r.s("Session")))targets.put(t.s("Session"),t.s("Name",t.s("Identity")));
                        V b=obj("session",r.s("Session"),"requestId",V.id());
                        if(targets.keys().length>0){
                            form.pick(b,"destination","目标玩家",targets);
                            form.button("传送到玩家",()->ui.confirm("传送",name+" → "+targets.s(b.s("destination")),()->save(path+"live",b.put("kind","teleport"))));
                        }
                        if(locations.all().length>0){
                            V points=names(locations.all(),"Id","Name");
                            form.pick(b,"point","目标地点",points);
                            form.button("传送到地点",()->ui.confirm("传送",name+" → "+points.s(b.s("point")),()->save(path+"live",b.put("kind","teleport_point"))));
                        }
                        present(form);
                    });
                    if(can("live.kick"))row.button("踢出","danger",()->{
                        V b=obj("kind","kick","session",r.s("Session"),"requestId",V.id());
                        Block form=detail("踢出 · "+name);form.input(b,"message","踢出原因");
                        action(form,"确认踢出",name,path+"live",b);present(form);
                    });
                }
            }
            Block history=view.group("指令回执");
            for(V r:data.arr("commands"))history.row(r.s("nickname",r.s("target",r.s("kind"))),time(r,"created")+"  "+r.s("kind")+"  "+r.s("destination_name")).badge(r.s("status"));
            show(view);
        });
    }
    private void banGroups(){
        get("ban-groups",data->{
            Block view=start();view.button("新建封禁组","primary",()->editBanGroup(new V()));
            for(V g:data.all()){
                Block row=view.group(g.s("name"));row.button("编辑范围",()->editBanGroup(g));
                String path="ban-groups/"+esc(g.s("id"))+"/penalties";
                row.button("封禁记录",()->get(path,list->{
                    Block d=detail(g.s("name"));
                    for(V r:rows(list).all()){
                        Block entry=d.row(person(r),r.s("original")+"  "+time(r,"at"));
                        if(!r.has("revoked"))action(entry,"解除封禁",person(r),path,obj("action","revoke","penaltyId",r.s("id")));
                    }present(d);
                }));
                row.button("新增封禁",()->{
                    Block form=detail("新增组封禁 · "+g.s("name"));V b=obj("action","ban","requestId",V.id());
                    form.input(b,"player","玩家 UID");form.input(b,"expires","到期时间，如 2027-05-01T12:00:00+08:00");form.check(b,"permanent","永久封禁");form.field(b,"original","封禁理由","memo");
                    form.button("确认封禁","danger",()->{
                        if(empty(b.s("player").trim())||empty(b.s("original").trim())||!b.b("permanent")&&(empty(b.s("expires"))||V.past(b.s("expires")))){ui.message("请填写玩家、原因及有效期限，或明确选择永久封禁");return;}
                        V req=obj("action","ban","player",b.s("player"),"original",b.s("original"),"requestId",b.s("requestId"),"expires",b.b("permanent")?null:b.s("expires"));
                        ui.confirm("组内封禁",g.s("name")+" · "+b.s("player")+" · "+req.s("expires","永久"),()->save(path,req));
                    });present(form);
                });
            }show(view);
        });
    }
    private void editBanGroup(V g){
        Block form=detail("封禁范围");V b=obj("name",g.s("name"),"id",g.at("id"));
        form.input(b,"name","组名");V options=scopes(false,false),active=checks(form.group("逻辑服"),g.sub("servers"),options);
        form.button("保存","primary",()->save("ban-groups",b.put("servers",select(active,options))));present(form);
    }
    private void management(){
        Block view=start();
        if(eq(page,"team")){
            Block members=view.group("管理成员");
            members.button("添加成员","primary",()->assign(new V()));
            for(V m:me.arr("members")){
                Block r=members.row(m.s("email"),m.s("group_name"));
                r.button("调整权限",()->assign(m));action(r,"移除",m.s("email"),"member",obj("action","revoke","email",m.s("email")));
            }
            Block groups=view.group("权限组");groups.button("新建权限组",()->editGroup(new V()));
            for(V g:me.arr("groups")){
                Block r=groups.row(g.s("name"),"优先级 "+g.s("priority")+"  ·  "+g.arr("permissions").length+" 项权限");
                r.button("编辑",()->editGroup(g));action(r,"删除",g.s("name"),"group",obj("action","delete","id",g.s("id")));
            }show(view);return;
        }
        if(eq(page,"branches")){
            get("branches",data->{
                view.button("新建同步组","primary",()->branch(data,new V()));
                V options=names(data.arr("servers"),"id","name");
                for(V g:data.arr("groups")){
                    Block row=view.group(g.s("name")).badge(g.b("enabled")?"同步中":"已暂停");
                    row.line("主服",options.s(g.s("leader")));
                    for(V s:data.arr("servers"))if(eq(s.s("branch_id"),g.s("id"))&&!eq(g.s("leader"),s.s("id")))row.line("分服",s.s("name"));
                    row.button("编辑与预览",()->branch(data,g));
                    for(String op:new String[]{g.b("enabled")?"pause":"resume","delete"})action(row,eq(op,"pause")?"暂停":eq(op,"resume")?"恢复同步":"删除",g.s("name"),"branches",obj("action",op,"id",g.s("id"),"revision",g.at("revision")));
                }show(view);
            });return;
        }
        if(!serverFilter(view,scopes(!eq(page,"operations"),false)))return;
        String path=base(f.s("server"));
        if(eq(page,"operations")){operations(view,path);return;}
        boolean list=eq(page,"titleList");
        Block bar=view.add("filter","","");bar.pick(f,"mode","来源",opts("","全部","personal","个人设置","group","身份组","native","游戏配置","inherited","分服继承"));query(bar,"称号、组名或 UID");
        get(path+"identity",data->{
            if(!list){
                view.button("新建身份组","primary",()->identity(data,path,new V(),true));
                view.button("添加成员",()->identity(data,path,new V(),false));
            }
            for(String kind:new String[]{"group","personal","native","inherited"}){
                if(!chosen("mode",kind))continue;
                boolean group=eq(kind,"group"),personal=eq(kind,"personal");
                Block records=view.group(group?"身份组":personal?"成员":"游戏与继承 · "+(eq(kind,"native")?"本服":"主服"));
                for(V m:data.arr(group?"groups":personal?"members":eq(kind,"native")?"nativeTitles":"inherited")){
                    V title=m.sub(group?"title":"effective_title");
                    String name=m.s("name",person(m)),text=join(title,"text").replace("、","");
                    if(!matches(name+" "+m.s("uid")+" "+text+" "+m.s("group_name")))continue;
                    Block row=records.row(name,m.s("group_name",m.s("source")));row.add("title",text,"").data=title;
                    V req=group?obj("groupId",m.s("id"),"revision",m.at("revision")):personal?obj("uid",m.s("uid"),"revision",m.at("revision")):obj("uid",m.s("uid"),"check",m.s("check"));
                    req.put("mode",kind);
                    row.button("编辑称号",()->{
                        Block editor=detail("称号 · "+name);
                        V fields=palette(editor,title);
                        editor.button("保存称号","primary",()->save(path+"identity",req.put("action","title.set").put("title",parts(fields,title))));
                        if(!empty(text))action(editor,"移除称号",name,path+"identity",obj("mode",kind,"action","title.remove","groupId",req.at("groupId"),"uid",req.at("uid"),"revision",req.at("revision"),"check",req.at("check")));
                        if(!group)editor.button("恢复来源",()->ui.confirm("恢复来源",name,()->save(path+"identity",req.put("action","title.restore"))));
                        present(editor);
                    });
                    if(personal||group)row.button(group?"组设置":"身份设置",()->identity(data,path,m,group));
                }
            }show(view);
        });
    }
    private V palette(Block form,V title){
        V[] a=title.all();String name="";for(V t:a)name+=t.s("text");
        V fields=obj("label",name,"first",a.length>0?a[0].s("color","#33ffff"):"#33ffff","last",a.length>1?a[a.length-1].s("color","#ffff00"):"#ffff00");
        Block group=form.group("称号样式");group.input(fields,"label","显示文字");
        group.pick(fields,"style","配色",opts("keep","保留原配色","solid","纯色","mix","交替","gradient","渐变"));
        group.input(fields,"first","主色 #RRGGBB");group.input(fields,"last","第二色 #RRGGBB");
        group.button("预览",()->{Block sample=detail("称号预览");sample.add("title","","").data=parts(fields,title);present(sample);});
        return fields;
    }
    private V parts(V fields,V title){return V.colors(fields,title);}
    private void identity(V data,String path,V m,boolean group){
        boolean exists=m.has(group?"id":"uid");Block edit=detail(group?"身份组":"成员身份");
        V b=obj("action",group?exists?"group.edit":"group.create":"member.save","revision",m.at("revision"));
        V rights=opts("all","全部权限","giveitem","发放物品","forceclass","强制角色","teleport","传送","bankick","封禁与踢出","other","其他");
        V values=group?checks(edit.group("原生权限"),m.sub("rights"),rights):new V();
        if(group){
            b.put("groupId",m.at("id")).put("name",m.s("name")).put("number",m.at("number")).put("panelAccess",m.b("panel_access")).put("reservedSlot",m.b("reserved_slot"));
            edit.input(b,"name","组名");edit.field(b,"number","编号","number");edit.check(b,"panelAccess","允许管理面板");edit.check(b,"reservedSlot","预留席位");
            if(exists)action(edit,"删除组",m.s("name"),path+"identity",obj("action","group.delete","groupId",m.s("id"),"revision",m.at("revision")));
        }else{
            b.put("uid",m.s("uid")).put("groupId",m.s("group_id")).put("number",m.at("title_number"));
            if(exists)edit.line("UID",m.s("uid"));else edit.input(b,"uid","玩家 UID");
            edit.pick(b,"groupId","身份组",names(data.arr("groups"),"id","name").put("","无"));
            V options=opts("","不关联管理账号");
            for(V a:data.arr("accounts"))options.put(a.s("account"),a.s("account_name",a.s("email",a.s("name")))+" · "+a.s("team_name"));
            if(m.has("bound_account")){options.put("","解除绑定并收回游戏身份组");b.put("accountId",m.s("bound_account"));if(!options.has(m.s("bound_account")))options.put(m.s("bound_account"),"保留当前绑定");}
            edit.pick(b,"accountId","关联账号",options);
        }
        V previous=m.sub(group?"title":"custom_title");V style=palette(edit,previous);
        edit.button("保存","primary",()->{
            if(group)b.put("number",empty(b.s("number"))?null:(Object)b.n("number")).put("rights",select(values,rights));
            else{
                if(empty(b.s("groupId")))b.put("groupId",null);
                if(empty(b.s("accountId")))b.put("accountId",null);
                for(V a:data.arr("accounts"))if(eq(a.s("account"),b.s("accountId")))b.put("teamId",a.s("team"));
            }
            b.put("title",parts(style,previous));
            if(!group&&m.has("bound_account")&&empty(b.s("accountId"))){
                ui.confirm("解除绑定",m.s("uid")+" 的游戏身份组也将被收回。",()->save(path+"identity",b.put("groupId",null)));
            }else save(path+"identity",b);
        });present(edit);
    }
    private void assign(V m){
        Block d=detail("成员权限");V b=obj("action","assign","email",m.s("email"));
        if(m.has("group_id"))b.put("group",m.s("group_id"));
        d.input(b,"email","成员邮箱");d.pick(b,"group","权限组",names(me.arr("groups"),"id","name"));
        d.button("保存","primary",()->save("member",b));present(d);
    }
    private void editGroup(V g){
        Block d=detail("权限组");V b=obj("action",g.has("id")?"update":"create","id",g.at("id"),"name",g.s("name"),"priority",g.s("priority","0"));
        d.input(b,"name","名称");d.field(b,"priority","优先级","number");
        V servers=scopes(false,false),groups=new V(),rights=new V();
        for(V s:me.arr("servers"))if(s.b("sync_enabled")&&s.has("sync_group"))groups.put(s.s("sync_group"),groups.s(s.s("sync_group"))+"  "+s.s("name"));
        for(V k:me.arr("available"))rights.put(k.val(),PortalData.permissions.s(k.val(),k.val()));
        V ss=checks(d.group("授权服"),g.sub("servers"),servers),gs=checks(d.group("同步组"),g.sub("sync_groups"),groups),rs=checks(d.group("权限"),g.sub("permissions"),rights);
        d.button("保存","primary",()->save("group",b.put("servers",select(ss,servers)).put("syncGroups",select(gs,groups)).put("permissions",select(rs,rights)).put("priority",b.n("priority"))));present(d);
    }
    private void branch(V data,V g){
        V options=new V();for(V s:data.arr("servers"))if(!s.has("branch_id")||eq(s.s("branch_id"),g.s("id")))options.put(s.s("id"),s.s("name"));
        Block form=detail("配置分服同步");V b=obj("name",g.s("name"));
        if(g.has("id"))b.put("id",g.s("id")).put("revision",g.at("revision")).put("leader",g.s("leader"));
        form.input(b,"name","同步组名");form.pick(b,"leader","主服",options);
        V selected=V.array();for(V s:data.arr("servers"))if(g.has("id")&&eq(s.s("branch_id"),g.s("id")))selected.add(s.s("id"));
        V servers=checks(form.group("分服"),selected,options);
        V features=opts("admins","管理员","native","原生配置","titles","称号","web","网页权限","bans","封禁与解封","native_bans","原生封禁","warnings","警告","rules","规则","templates","模板","hours","管理时长");
        V active=checks(form.group("同步内容"),g.sub("features"),features);
        form.button("预览同步","primary",()->{
            servers.put(b.s("leader"),true);b.put("servers",select(servers,options)).put("features",select(active,features));
            post("branches",b.put("action","preview"),r->{
                Block review=detail("确认同步范围");review.text=b.s("name")+" · "+options.s(b.s("leader"));
                for(String id:options.keys())if(servers.b(id))review.line(eq(id,b.s("leader"))?"主服":"分服",options.s(id));
                for(String id:features.keys())if(active.b(id))review.line("同步项",features.s(id));
                for(V p:r.arr("preview"))review.row(p.s("name"),"新增管理账号 "+p.s("added","0")+" · 继承 UID "+join(p.sub("inherited"),"")+" · 跳过 UID "+join(p.sub("skipped"),""));
                review.button("启用同步","primary",()->save("branches",b.put("action","save").put("stamp",r.s("stamp"))));present(review);
            });
        });present(form);
    }
    private void operations(Block view,String path){
        V tabs=new V();
        if(owner()||can("rule.read","rule.edit"))tabs.put("rules","警告规则");
        if(owner()||can("template.edit","rule.read"))tabs.put("templates","处罚模板");
        if(owner())tabs.put("cooperation","合作与同步").put("announcements","公告").put("durations","常用时长");
        if(owner()||can("proposal.read","proposal.submit"))tabs.put("proposals","全局封禁提案");
        if(owner()||can("audit.read"))tabs.put("events","游戏事件");
        if(tabs.keys().length==0){show(view);return;}
        view.pick(f,"tab","管理项目",tabs).action=()->refresh();
        String key=f.s("tab"),url=path+key;
        if(eq(key,"cooperation")){
            get(path+"invites",data->{
                V b=obj("action","invite");view.input(b,"destination","目标服务器 ID");view.button("发起邀请",()->save(url,b));
                for(V invite:data.all()){
                    Block row=view.row(invite.s("name",invite.s("source")),invite.s("status"));
                    action(row,"接受","接受合作邀请",url,obj("action","accept","invite",invite.s("id")));
                    action(row,"拒绝","拒绝合作邀请",url,obj("action","reject","invite",invite.s("id")));
                }
                action(view,"校对规则与模板","将按合作组设置同步",url,obj("action","reconcile"));
                action(view,"退出合作组","收回按合作组授予的权限",url,obj("action","leave"));show(view);
            });return;
        }
        get(url,data->{
            if(one(key,"rules","templates")){
                boolean rules=eq(key,"rules"),edit=owner()||can(rules?"rule.edit":"template.edit");
                if(edit)view.button(rules?"新增规则":"新增模板","primary",()->rule(url,rules,new V()));
                for(V item:data.all()){
                    Block row=view.row(rules?item.s("threshold")+" 次警告 · "+item.s("disposition"):item.s("body"),rules?item.s("seconds")+" 秒":item.s("tag"));
                    if(edit){
                        row.button("编辑",()->rule(url,rules,item));
                        action(row,"删除",row.title,url,obj("action","delete",rules?"ruleId":"templateId",item.s(rules?"family":"id"),"version",item.at("version")));
                    }
                }
                if(owner()){
                    get(path+"moderation-config",config->{
                        for(V c:config.all()){
                            boolean enabled=c.b(rules?"auto_actions":"translate");
                            action(view,(enabled?"停用":"启用")+(rules?"自动处置":"自动翻译"),"仅影响当前逻辑服",path+(rules?"automation":"translation"),obj("enabled",!enabled));
                        }
                        if(rules){
                            V target=new V();view.input(target,"player","玩家 UID");action(view,"重置警告计数","清空玩家的有效警告计数",path+"reset",target);
                            get(path+"dispositions",receipts->{Block log=view.group("处置回执");for(V r:receipts.all())log.row(person(r),r.s("disposition")+"  "+time(r,"at")).badge(r.s("status"));show(view);});
                        }else show(view);
                    });return;
                }
            }else if(eq(key,"durations")){
                for(V r:data.all()){
                    V b=obj("text",join(r.sub("duration_presets"),"").replace("、",","));
                    view.input(b,"text","常用时长，用逗号分隔");view.button("保存",()->{
                        V presets=V.array();for(String t:V.split(b.s("text").replace("，",","),","))if(!empty(t.trim()))presets.add(t.trim());save(url,obj("presets",presets));
                    });
                }
            }else if(eq(key,"announcements")){
                view.button("发布公告","primary",()->{
                    Block d=detail("发布公告");V b=obj("action","publish","game",true,"player",false);
                    d.input(b,"title","标题");d.field(b,"body","公告内容","memo");d.input(b,"starts","开始时间，如 2027-01-02T12:00:00+08:00");d.input(b,"expires","结束时间");
                    action(d,"确认发布","在当前游戏服显示公告",url,b);present(d);
                });
                for(V r:data.all())action(view.row(r.s("title"),r.s("body")+"  "+time(r,"expires")),"撤回",r.s("title"),url,obj("action","revoke","announcementId",r.s("id")));
            }else if(eq(key,"proposals")){
                if(can("proposal.submit")||owner())view.button("提交全局封禁",()->propose(scopes(false,false)));
                for(V p:data.all())view.row(person(p),p.s("description")).badge(p.s("status"));
            }else for(V r:rows(data).all())event(view,r);
            show(view);
        });
    }
    private void rule(String url,boolean rule,V item){
        Block edit=detail(rule?"警告规则":"处罚模板");V b=obj("action",item.has("version")?"edit":"create","version",item.at("version"));
        if(rule){
            b.put("ruleId",item.at("family")).put("threshold",item.s("threshold","1")).put("seconds",item.s("seconds","0"));
            if(item.has("disposition"))b.put("disposition",item.s("disposition"));
            edit.field(b,"threshold","警告阈值","number");edit.pick(b,"disposition","自动处置",opts("popup","弹窗","broadcast","广播","mute","禁言","kick","踢出","ban","封禁"));edit.field(b,"seconds","时长（秒）","number");
        }else{
            b.put("templateId",item.at("id")).put("kind",item.s("kind","both")).put("body",item.s("body")).put("tag",item.s("tag")).put("minSeconds",item.at("min_seconds")).put("maxSeconds",item.at("max_seconds"));
            edit.pick(b,"kind","类型",opts("both","警告和封禁","warning","警告","ban","封禁"));edit.input(b,"tag","标签");edit.field(b,"body","理由","memo");
            edit.field(b,"minSeconds","最短时长（秒）","number");edit.field(b,"maxSeconds","最长时长（秒）","number");
        }
        edit.button("保存","primary",()->{
            for(String k:new String[]{"minSeconds","maxSeconds","threshold","seconds"})if(b.has(k))b.put(k,empty(b.s(k))?null:(Object)b.n(k));
            save(url,b);
        });present(edit);
    }
    private void administration(){
        Block view=start();
        if(eq(page,"sessions")){
            get("sessions",sessions->get("mfa",mfa->{
                Block auth=view.group("两步验证").badge(mfa.b("enabled")?"已启用":"未启用");
                if(mfa.b("available")||mfa.b("enabled"))auth.button(mfa.b("enabled")?"关闭验证":"绑定验证器",()->configureMfa(mfa.b("enabled")));
                Block devices=view.group("登录设备");
                for(V s:sessions.all()){
                    Block r=devices.row(s.s("client_label","未登记客户端"),time(s,"created_at")+" · 到期 "+time(s,"expires"));
                    if(s.b("current"))r.badge("当前会话");
                    else action(r,"注销会话",r.title,"sessions/"+esc(s.s("session_id"))+"/revoke",new V());
                }view.button("检查客户端更新",()->ui.updates());view.button("退出账号","danger",()->ui.logout());show(view);
            }));return;
        }
        if(eq(page,"alerts")){
            get("alerts",data->{
                V labels=opts("node_offline","节点失联","game_stale","插件心跳异常","restart_limit","重启频率过高","supervisor_error","进程守护异常");
                Block bar=view.add("filter","","");bar.pick(f,"status","状态",opts("","全部","open","未确认","closed","已确认")).action=()->refresh();
                for(V r:data.all()){
                    boolean seen=r.has("acknowledged_at");if(!chosen("status",seen?"closed":"open"))continue;
                    Block row=view.row(labels.s(r.s("code"),r.s("code")),r.s("subject")+"  "+time(r,"seen")).badge(seen?"已确认":"待检查");
                    row.button(seen?"重新打开":"确认告警",()->save("alerts/"+esc(r.s("alert_key"))+"/acknowledgment",obj("action",seen?"reopen":"acknowledge","occurrence",r.at("occurrence"))));
                }show(view);
            });return;
        }
        if(eq(page,"botKeys")){
            get("community?view=keys",data->{
                Block section=view.group("群助手接入");
                if(data.all().length==0)section.button("生成密钥","primary",()->botKey(new V()));
                for(V r:data.all()){
                    Block row=section.row("••••••"+r.s("suffix"),time(r,"created"));
                    row.button("重置",()->ui.confirm("重置密钥","旧密钥会立即失效",()->botKey(r)));
                    action(row,"吊销","群助手将停止同步","community",obj("action","key.revoke","key",r.s("id")));
                }show(view);
            });return;
        }
        if(eq(page,"siteSettings")){settings(view);return;}
        if(one(page,"accounts","workspaces")){
            boolean accounts=eq(page,"accounts");Block bar=view.add("filter","","");
            bar.pick(f,"status","状态",opts("","全部","active","启用","disabled","停用"));
            if(accounts)bar.pick(f,"role","角色",opts("","全部","owner","服主","member","管理成员","admin","平台管理员","reviewer","审核员"));
            query(bar,"名称或邮箱");
            get((accounts?"accounts":"/api/platform/workspaces")+"?page="+f.n("offset")+"&"+params("q","role","status"),data->{
                Block table=view.group(label(page));
                for(V r:data.arr(accounts?"accounts":"workspaces")){
                    if(accounts){
                        Block row=table.row(r.s("name"),r.s("email",r.s("id"))+" · "+r.s("sessions","0")+" 个会话").badge(r.has("disabled_at")?"停用":"启用");
                        row.button("管理",()->account(r,eq(r.s("id"),data.s("currentAccount"))));
                    }else table.row(r.s("name"),r.s("owner_name")+" · "+r.s("members")+" 名成员").badge(r.s("connected")+" / "+r.s("instances")+" 在线").button("查看空间",()->workspace(r.s("id")));
                }pages(view,data.b("hasMore"),1);show(view);
            });return;
        }
        logs(view);
    }
    private void configureMfa(boolean enabled){
        Block d=detail(enabled?"关闭两步验证":"绑定验证器");V b=new V();d.field(b,"password","当前密码","secret");
        if(enabled){d.input(b,"otp","动态码或备用码");action(d,"关闭两步验证","后续登录不再要求动态码","mfa/disable",b);}
        else d.button("下一步","primary",()->post("mfa/start",b,setup->{
            Block check=detail("确认动态码");check.text="在验证器中添加 "+setup.s("account")+"，选择基于时间的六位动态码。";
            check.line("设置密钥",setup.s("key"));V code=new V();check.input(code,"otp","动态码");
            check.button("确认绑定","primary",()->post("mfa/confirm",code,r->secret("请离线保存备用码",join(r.sub("backupCodes"),"").replace("、","\n"))));present(check);
        }));present(d);
    }
    private void secret(String name,String value){
        Block d=detail(name);d.text="仅本次显示，请妥善保管。";d.line("内容",value);d.button("复制",()->ui.copy(value));d.button("完成","primary",()->open(page));
        parents.clear();root=null;present(d);
    }
    private void botKey(V k){post("community",obj("action",k.has("id")?"key.reset":"key.create","key",k.at("id")),r->secret("群助手密钥",r.s("key")));}
    private void account(V r,boolean own){
        Block d=detail(r.s("name"));d.text=r.s("email",r.s("id"));String path="accounts/"+esc(r.s("id"));
        V b=obj("action","rename","name",r.s("name"));d.input(b,"name","显示名称");d.button("保存名称","primary",()->save(path,b));
        if(!own){
            V options=r.has("disabled_at")?opts("enable","启用账号"):opts("disable","停用账号");
            if(r.has("email")){
                options.put("signout","注销全部会话").put(r.b("owner_enabled")?"revoke-owner":"grant-owner",r.b("owner_enabled")?"收回服主权限":"授予服主权限");
                if(!r.has("disabled_at")||r.b("platform"))options.put(r.b("platform")?"revoke-admin":"grant-admin",r.b("platform")?"收回中心管理权限":"授予中心管理权限");
                if(!r.has("disabled_at")||r.b("reviewer"))options.put(r.b("reviewer")?"revoke-reviewer":"grant-reviewer",r.b("reviewer")?"收回审核权限":"授予审核权限");
                if(!r.has("disabled_at"))d.button("重置密码",()->{
                    Block form=detail("签发一次性恢复链接");V auth=new V();form.text=d.text;
                    form.field(auth,"password","本人密码","secret");form.input(auth,"otp","本人动态码");
                    form.button("生成链接",()->ui.confirm(form.title,d.text,()->post(path+"/password-reset",auth,result->secret("一次性恢复链接","https://station.example.org"+result.s("resetPath")))));present(form);
                });
            }
            for(String op:options.keys())action(d,options.s(op),r.s("name")+" · "+d.text,path,obj("action",op,"name",r.s("name")));
        }present(d);
    }
    private void workspace(String id){
        get("/api/platform/workspaces/"+esc(id),data->{
            V o=data.sub("owner"),counts=data.sub("counts");Block d=detail(o.s("name"));
            d.line("服主",o.s("owner_name"));d.line("邮箱",o.s("owner_email"));d.line("主机",counts.s("hosts"));d.line("权限组",counts.s("roles"));
            for(V s:data.arr("servers"))d.row(s.s("name"),time(s,"last_poll")).badge(status(s)).button("控制台",()->openWith("fleet",obj("server",s.s("id"))));
            for(V m:data.arr("members"))d.row(m.s("email"),m.s("group_name"));
            present(d);
        });
    }
    private void settings(Block view){
        get("site-settings",data->{
            V p=data.sub("policy"),gov=data.sub("governance");
            V labels=opts("siteName","站点名称","siteDescription","简介","loginAnnouncement","登录公告","supportEmail","联系邮箱","rulesUrl","规则链接","privacyUrl","隐私链接","ownerRegistration","允许服主注册","memberRegistration","允许成员注册","passwordMinimum","密码最短长度","sessionHours","网页会话时长（小时）","platformMfa","强制平台两步验证","codeMinutes","验证码有效分钟数","codeCooldownSeconds","发送间隔（秒）","codeAttempts","验证次数上限","capLogin","登录人机验证","capSendCode","发送验证码人机验证","capSignup","注册人机验证","maintenance","维护模式","maintenanceMessage","维护说明","nodeOfflineSeconds","节点失联阈值（秒）","alertLoginFailures","登录失败告警阈值","alertBanActions","封禁告警阈值","evidenceRetentionDays","证据保留天数");
            Block sections=view.group("站点配置");
            for(String tab:new String[]{"general","access","security","maintenance","governance"}){
                String title=opts("general","基本信息","access","账号与访问","security","验证策略","maintenance","运维与告警","governance","全局封禁与申诉方式").s(tab);
                link(sections,"siteSettings",title,"",()->{
                    Block d=detail(title);
                    if(eq(tab,"governance")){
                        V b=obj("permanent",gov.at("permanent"),"temporary",gov.at("temporary"),"appealGroup",gov.s("appeal_group"));
                        d.input(b,"permanent","永久封禁");d.input(b,"temporary","临时封禁");
                        d.field(b,"appealGroup","联系方式，每行填写渠道和号码或链接","memo");
                        d.button("保存","primary",()->save("/api/reviews/settings",b));
                    }else{
                        V b=new V();for(String key:p.keys())b.put(key,p.at(key));
                        for(String k:labels.keys()){
                            String group=one(k,"siteName","siteDescription","loginAnnouncement","supportEmail","rulesUrl","privacyUrl")?"general":one(k,"ownerRegistration","memberRegistration","passwordMinimum","sessionHours","platformMfa")?"access":one(k,"codeMinutes","codeCooldownSeconds","codeAttempts","capLogin","capSendCode","capSignup")?"security":"maintenance";
                            if(!eq(group,tab))continue;
                            d.field(b,k,labels.s(k),one(k,"ownerRegistration","memberRegistration","platformMfa","capLogin","capSendCode","capSignup","maintenance")?"check":one(k,"siteName","supportEmail","rulesUrl","privacyUrl")?"input":one(k,"siteDescription","loginAnnouncement","maintenanceMessage")?"memo":"number");
                        }
                        d.button("保存","primary",()->{
                            for(Block item:d.children)if(eq(item.type,"number"))b.put(item.key,b.n(item.key));
                            ui.confirm("更新站点配置",title,()->save("site-settings",obj("revision",data.at("revision"),"policy",b)));
                        });
                    }present(d);
                });
            }
            view.button("测试邮件",()->save("site-settings/check-mail",new V()));show(view);
        });
    }
    private void event(Block view,V r){
        String name=r.s("operation",r.s("summary",r.s("kind",r.s("event_type","记录"))));
        Block row=view.row(name,time(r,"at")+"  "+r.s("server_name")+"  "+r.s("actor_name",r.s("nickname",r.s("actor"))));
        row.button("详情",()->{
            Block d=detail(name);d.line("时间",time(r,"at"));
            V labels=opts("actor_name","操作人","server_name","逻辑服","nickname","玩家","player","玩家 ID","target","目标","role","身份","reason","原因","message","消息","description","说明","original","原文","detail","详情","before_data","变更前","after_data","变更后","ip","来源 IP");
            for(String key:labels.keys())if(r.has(key))d.line(labels.s(key),V.describe(r.at(key)));
            present(d);
        });
    }
    private void logs(Block view){
        boolean directory=eq(page,"playerHistory"),game=eq(page,"gameLogs");
        Block bar=view.add("filter","","");
        if(directory){
            V games=center()||reviewer()?opts("","全部游戏","classified","Classified Site","scpsl","Secret Laboratory"):new V();
            if(!center()&&!reviewer())for(V server:me.arr("servers")){
                String gameId=server.s("game_kind");games.put(gameId,eq(gameId,"classified")?"Classified Site":"Secret Laboratory");
            }
            if(games.keys().length==0){view.text="暂无可查看档案的授权服";show(view);return;}
            bar.pick(f,"game","游戏",games).action=()->{f.put("beforeAt","").put("beforeGame","").put("beforePlayer","");refresh();};
        }else if(me.arr("servers").length>0)bar.pick(f,"server","逻辑服",scopes(game,true));
        if(game){
            bar.pick(f,"view","日志范围",opts("important","重要日志","all","全部日志"));
            bar.input(f,"from","起始时间（ISO 8601）");bar.input(f,"to","结束时间（ISO 8601）");
        }
        if(directory)bar.input(f,"q","玩家 UID 或昵称");
        else{bar.input(f,"player","玩家 UID");bar.input(f,"kind","类型");if(!game)bar.input(f,"actor","操作人");}
        bar.button("查询","primary",()->{f.put("before","").put("beforeAt","").put("beforeGame","").put("beforePlayer","");refresh();});bar.button("重置",()->open(page));
        String query=directory?archiveScope(f.s("game"),"")+"&q="+esc(f.s("q")):params("server","player","kind","actor","q","view","from","to"),url=directory?"player-directory":game?"game-logs":"audit";
        if(!directory&&!game&&(can("audit.export")||center()||owner()))view.button("导出审计",()->ui.download("audit/export?"+query,null,"audit.csv"));
        get(url+"?"+query+"&"+params("before","beforeAt","beforeGame","beforePlayer"),data->{
            Block list=view.group(label(page));
            for(V r:data.arr("rows")){
                if(directory)list.row(person(r),time(r,"at")+" · "+r.s("warnings","0")+" 次警告 · "+r.s("bans","0")+" 次封禁").button("全局档案",()->archive(r,""));
                else event(list,r);
            }
            if(data.has("next"))view.button("下一页",()->{
                V next=data.sub("next");if(directory)f.put("beforeAt",next.s("at")).put("beforeGame",next.s("game")).put("beforePlayer",next.s("player"));else f.put("before",next.val());
                reset=true;refresh();
            });show(view);
        });
    }
    private void archive(V r,String cursor){
        String scope=archiveScope(r.s("game_kind"),"");
        if(empty(scope)){ui.message("此游戏暂无可用授权服");return;}
        get("player-archive?player="+esc(r.s("player"))+"&"+scope+cursor,data->{
            Block d=detail(person(r));for(V item:data.arr("rows"))event(d,item);
            V next=data.sub("next");if(next.has("id"))d.button("更多记录",()->archive(r,"&beforeAt="+esc(next.s("at"))+"&beforeId="+esc(next.s("id"))));present(d);
        });
    }
    private void fleet(){
        Block view=start();
        if(eq(page,"platform")){
            get("/api/platform/overview",data->{
                V totals=data.sub("totals");Block metrics=view.add("metrics","","");
                metrics.line("逻辑服",""+data.arr("servers").length);metrics.line("待审提案",totals.s("proposals","0"));metrics.line("待办申诉",totals.s("appeals","0"));
                Block bar=view.add("filter","","");query(bar,"服名或版本");
                for(V s:data.arr("servers"))if(matches(s.s("name")+" "+s.s("plugin_version")))serverRow(view,s);
                show(view);
            });return;
        }
        if(eq(page,"servers")&&!owner()){
            for(V s:me.arr("servers"))serverRow(view,s);show(view);return;
        }
        get("v2/fleet",data->{
            if(eq(page,"servers")||eq(page,"fleet")){
                if(center()||owner())view.button("创建逻辑服","primary",()->createServer(data));
                if(center())versions(view,data);
            }
            Block bar=view.add("filter","","");bar.pick(f,"list","列表",opts("active","在用","retired","回收站")).action=()->refresh();
            query(bar,"服名、主机、空间或版本");
            V selected=new V();Block table=view.group("逻辑服");
            for(V s:data.arr("rows")){
                if(s.has("retired_at")!=eq(f.s("list"),"retired")||!matches(s.s("name")+" "+s.s("host_name")+" "+s.s("workspace_name")+" "+s.s("plugin_version")))continue;
                Block row=table.row(s.s("name"),s.s("workspace_name",s.s("host_name"))+" · "+s.s("plugin_version","版本待上报")).badge(s.has("retired_at")?"已移除":status(s));
                row.button(s.has("retired_at")?"查看":eq(page,"servers")?"接入与下载":"管理",()->manage(data,s));
                if(eq(f.s("server"),s.s("id")))selected=s;
            }
            show(view);
            if(selected.has("id")){f.put("server","");manage(data,selected);}
        });
    }
    private void serverRow(Block view,V s){
        Block r=view.row(s.s("name"),time(s,"last_poll")+"  ·  "+s.s("plugin_version","等待回报")).badge(status(s));
        r.button("连接详情",()->connection(s));if(allowed("fleet"))r.button("控制台",()->openWith("fleet",obj("server",s.s("id"))));
    }
    private void connection(V s){
        Block d=detail(s.s("name"));d.text=status(s);
        d.line("服务器 ID",s.s("id"));d.line("游戏",s.s("game_kind"));d.line("节点心跳",time(s,"last_poll"));d.line("游戏插件",s.s("plugin_version","—"));d.line("守护版本",s.s("node_version","—"));
        d.button("复制服务器 ID",()->ui.copy(s.s("id")));if(allowed("fleet"))d.button("控制台",()->openWith("fleet",obj("server",s.s("id"))));present(d);
    }
    private void enroll(boolean platform){get("v2/fleet",data->createServer(data));}
    private void createServer(V data){
        Block d=detail("创建逻辑服");V b=obj("serverId",V.id(),"workspace",me.sub("workspace").s("id"));
        if(center()){V spaces=names(data.arr("spaces"),"id","name");spaces.put("","未分配");d.pick(b,"workspace","所属空间",spaces);}
        d.input(b,"name","服名");d.pick(b,"game","游戏",opts("classified","Classified Site","scpsl","Secret Laboratory"));
        d.button("创建","primary",()->save("server",b));present(d);
    }
    private void versions(Block view,V data){
        V p=data.sub("plugin"),policy=obj("actor",data.s("actor"),"revision",p.at("revision"),"digest",p.at("digest"),"pilot",data.sub("pilot").at("plugin"),"minimum",p.s("minimum"));
        for(String kind:new String[]{"plugin","node"}){
            boolean plugin=eq(kind,"plugin");String version=plugin?p.s("latest"):data.s("nodeLatest");
            Block section=view.group(plugin?"插件版本管理":"守护版本管理").badge(empty(version)?"暂无发布版":version);
            if(!empty(version))section.button("下载更新文件",()->ui.download("v2/fleet/update-package",obj("actor",data.s("actor"),"version",version,"kind",kind,"digest",plugin?p.at("digest"):data.at("nodeDigest")),"Station-"+kind+"-"+version+".zip"));
            if(plugin){
                section.input(policy,"minimum","最低插件版本，留空关闭");
                section.button("保存并执行",()->ui.confirm("保存最低版本","低于要求的服务器只能更新插件。目标版本 "+policy.s("minimum","不限制"),()->save("v2/fleet/plugin-policy",policy.put("action","minimum"))));
                if(!empty(version))section.button("批量更新守护服",()->ui.confirm("批量更新插件","将向符合条件的守护服下发 "+version+"，空服时可能重启游戏。",()->save("v2/fleet/plugin-policy",policy.put("action","all").put("minimum",p.s("minimum")))));
            }else if(!empty(version))section.button("批量更新守护",()->{
                Block d=detail("选择待升级守护");V choices=new V();
                for(V s:data.arr("rows"))if(canNode(s,data)){choices.put(s.s("id"),false);d.check(choices,s.s("id"),s.s("name")+" · "+s.s("node_version"));}
                if(choices.keys().length==0)d.text="没有可自动升级的守护程序";
                else d.button("开始更新","primary",()->ui.confirm("升级守护","将逐台提交，可能导致停服，失败时游戏保持停止。",()->batch(data,choices,0)));
                present(d);
            });
        }
        Block teams=view.group("中心运维组");teams.button("新建运维组",()->team(data,new V()));
        for(V t:data.arr("teams"))teams.row(t.s("name"),t.arr("servers").length+" 台逻辑服").button("编辑",()->team(data,t));
    }
    private void team(V data,V t){
        Block d=detail("运维组");V b=obj("id",t.s("id",V.id()),"name",t.s("name"),"actor",data.s("actor"),"version",t.n("version"),"duty",t.s("duty","observer"),"members",t.sub("members").all().length==0?V.array():t.sub("members"),"names",t.at("names"));
        d.pick(b,"duty","组内职责",opts("observer","观察员","operator","运维员","supervisor","主管"));
        V staff=obj("ids",join(t.sub("members"),"").replace("、",","));d.input(staff,"ids","成员账号 ID，逗号分隔");
        d.input(b,"name","组名");V options=names(data.arr("rows"),"id","name"),values=checks(d.group("服务器"),t.sub("servers"),options);
        d.button("保存","primary",()->{
            V members=V.array();for(String id:V.split(staff.s("ids").replace("，",","),","))if(!empty(id.trim()))members.add(id.trim());
            save("v2/fleet/teams",b.put("members",members).put("servers",select(values,options)).put("action","save"));
        });
        if(t.has("id"))d.button("删除组","danger",()->ui.confirm("删除运维组",t.s("name"),()->save("v2/fleet/teams",b.put("action","delete"))));present(d);
    }
    private boolean canNode(V s,V data){
        if(s.b("update_only")||s.b("center_locked")||s.has("retired_at")||!s.b("connected")||!s.b("node_updater")||!s.b("recent")||!eq(s.s("process_owner"),"managed")||!data.has("nodeDigest")||s.b("restart_pending")||one(s.s("rollout"),"queued","waiting_stop")||eq(s.s("plugin_job"),"installed")&&!s.b("plugin_verified")||!V.older(s.s("node_version"),data.s("nodeLatest")))return false;
        if(eq(s.s("process_status"),"stopped"))return eq(s.s("desired_process"),"stopped");
        return eq(s.s("process_status"),"running")&&eq(s.s("desired_process"),"running")&&!s.b("restart_paused")&&!s.b("maintenance")&&s.b("process_control_v2")&&eq(s.s("process_ack_revision"),s.s("revision"))&&s.has("game_session")&&s.has("players")&&s.n("players")==0&&eq(s.s("round_state"),"waiting");
    }
    private void batch(V data,V picked,int start){
        V[] rows=data.arr("rows");for(int i=start;i<rows.length;i++){
            V s=rows[i];if(!picked.b(s.s("id"))||!canNode(s,data))continue;
            int next=i+1;post("v2/fleet/"+s.s("id")+"/node-update",nodeBody(s,data,true),result->batch(data,picked,next));return;
        }saved(data);
    }
    private V nodeBody(V s,V data,boolean batch){
        return obj("actor",data.s("actor"),"current",s.s("node_version"),"version",data.s("nodeLatest"),"digest",data.s("nodeDigest"),"batch",batch,
            "pilot",data.sub("pilot").at("node"),"credential",s.at("credential_revision"),"cycle",eq(s.s("process_status"),"running"),"revision",s.at("revision"),"session",s.at("game_session"));
    }
    private void manage(V data,V s){
        Block d=detail(s.s("name"));String id=s.s("id"),path="v2/fleet/"+id,actor=data.s("actor");
        d.text=s.has("retired_at")?"移除于 "+time(s,"retired_at"):status(s);
        if(s.has("retired_at")){if(center()||!s.b("removed_by_center")&&eq(s.s("retired_by"),actor))control(d,data,s,"restore","恢复逻辑服");present(d);return;}
        Block m=d.add("metrics","","");m.line("在线人数",s.s("players",s.s("player_count","—")));m.line("插件版本",s.s("plugin_version","—"));m.line("守护版本",s.s("node_version","—"));
        boolean supervisor=center()||eq(s.s("duty"),"supervisor");
        boolean audit=s.has("appeal")&&!s.has("decision");
        if(supervisor&&s.b("center_locked")&&!audit)control(d,data,s,"unlock","解除中心锁定");
        if(owner()&&s.b("center_locked")&&!audit)control(d,data,s,"appeal","申请复核");
        if(supervisor&&audit&&!eq(s.s("applicant"),actor))control(d,data,s,"review","处理复核");
        if(!owner()&&!supervisor&&eq(s.s("duty"),"observer")){d.text="当前仅有查看权限";present(d);return;}
        if(!s.b("center_locked")){
            V plugin=data.sub("plugin");Block upgrades=d.group("运行与守护");
            upgrades.line("插件发布版",plugin.s("latest","暂无"));upgrades.line("守护发布版",data.s("nodeLatest","暂无"));
            if(owner()&&s.sub("offer").b("ready")){
                V b=obj("actor",actor,"current",s.s("plugin_version"),"digest",plugin.at("digest"),"revision",s.at("revision"),"credential",s.at("credential_revision"));
                if(s.b("mcsm"))b.put("panelStamp",s.s("panel_stamp")).put("boot",s.at("plugin_boot")).put("resume",s.b("plugin_online")).put("allowHttp",s.b("panel_http"));
                action(upgrades,"更新插件",s.s("name")+" → "+plugin.s("latest")+"，可能重启游戏。"+(s.b("panel_http")?"使用 HTTP 明文连接面板。":""),path+"/plugin-update",b);
            }
            if(center()&&plugin.has("latest")&&!s.b("mcsm"))action(upgrades,"下发插件更新",s.s("name")+" · 空服时可能重启游戏","v2/fleet/plugin-policy",obj("action","single","actor",actor,"server",id,"pilot",data.sub("pilot").at("plugin"),"revision",plugin.at("revision"),"digest",plugin.at("digest"),"minimum",plugin.s("minimum")));
            if(owner())upgrades.button("仅下载更新文件",()->ui.download("package",obj("serverId",id,"filesOnly",true),"Station-update-"+id+".zip"));
            if(s.b("update_only")){d.text="请先将插件更新至最低版本";present(d);return;}
            if(canNode(s,data))action(upgrades,"更新守护","游戏可能短暂停服，失败将保持停止。",path+"/node-update",nodeBody(s,data,false));
            if(s.b("issued")&&data.has("nodeLatest"))upgrades.button("下载守护程序",()->ui.download(path+"/node-package",obj("actor",actor,"version",data.s("nodeLatest")),"Station-Node.zip"));
            boolean managed=eq(s.s("process_owner"),"managed");
            Block process=d.group("进程管理");
            if(managed){
                if(s.b("node_service"))control(process,data,s,s.b("boot_resume")?"bootOff":"bootOn",s.b("boot_resume")?"关闭开机恢复":"开启开机恢复");
                if(s.b("maintenance"))control(process,data,s,"end","结束维护");
                else{
                    if(eq(s.s("process_status"),"running")){
                        control(process,data,s,"restart","安全重启");control(process,data,s,"stop","停止游戏");
                        control(process,data,s,eq(s.s("desired_process"),"running")?"pause":"resume",eq(s.s("desired_process"),"running")?"暂停自动重启":"恢复自动重启");
                        if((center()||owner())&&s.b("recent")&&s.has("game_session")&&s.has("game_pid")&&!s.b("mcsm"))control(process,data,s,"terminate","立即结束游戏进程");
                    }else control(process,data,s,"start","启动游戏");
                    control(process,data,s,"maintain","停服维护");
                }
            }else process.text="游戏由外部面板启停";
            if(s.b("mcsm"))process.button("MCSManager 实例",()->desk(data,s,"info","",0));
            if(owner()&&!managed)process.button(s.b("mcsm")?"管理绑定":"连接 MCSManager",()->bind(data,s));
            if(center()&&s.b("issued"))process.button("主机进程",()->desk(data,s,"processes","",0));
            if(s.b("mcsm")||s.b("issued"))d.button("文件管理",()->desk(data,s,"list","",0));
            if(owner())d.button("接入与更换凭据",()->deployment(s));
            if(center()||owner()){
                Block config=d.group("管控与移除");
                config.button("修改服名",()->{
                    V b=obj("name",s.s("name"),"previousName",s.s("name"));Block rename=detail("修改服名");rename.input(b,"name","服名");
                    rename.button("保存","primary",()->save("server/"+id+"/name",b));present(rename);
                });
                if(supervisor&&!audit)control(config,data,s,"lock","中心锁定");
                if(center()){control(config,data,s,"transfer","移交空间");control(config,data,s,"grant","分配运维权限");}
                if(!eq(s.s("duty"),"observer"))control(config,data,s,"sync","重新同步策略");
                control(config,data,s,center()?"remove":"detach",center()?"移入回收站":"仅移除接入");
            }
        }present(d);
    }
    private void control(Block where,V data,V s,String op,String title){
        where.button(title,()->{
            V b=obj("action",op,"actor",data.s("actor"),"session",s.at("game_session"),"revision",s.at("revision"),"everConnected",s.b("ever_connected"),"credentialRevision",s.at("credential_revision"),"requestId",V.id());
            Block form=detail(title);form.text=s.s("name")+" · "+s.s("id");
            if(eq(op,"transfer"))form.pick(b,"destination","目标空间",names(data.arr("spaces"),"id","name"));
            if(eq(op,"grant")){form.input(b,"account","账号 ID");form.pick(b,"duty","权限",opts("observer","只读","operator","运维","supervisor","主管","remove","收回权限"));}
            if(one(op,"lock","unlock","remove","detach","restore","appeal"))form.field(b,"description","操作原因","memo");
            if(eq(op,"review")){
                b.put("appeal",s.at("appeal"));form.line("申请理由",s.s("description"));
                form.pick(b,"decision","复核决定",opts("reject","驳回","approve","通过"));form.field(b,"comment","复核意见","memo");
            }
            String effect=one(op,"stop","terminate","restart","maintain")?"游戏可能停止，在线玩家将断开。":"请核对操作范围。";
            action(form,"确认"+title,form.text+"\n"+effect,"v2/fleet/"+s.s("id"),b);present(form);
        });
    }
    private void deployment(V s){
        String id=s.s("id"),path="server/"+id;Block d=detail("接入与下载");d.text=s.s("name");
        V fields=obj("mode",s.s("deploy_mode",s.b("mcsm")?"mcsm":eq(s.s("process_owner"),"platform")?"platform":"managed"),"gamePort",s.s("deploy_port",s.s("game_port")),"deployRevision",s.at("deploy_revision"));
        if(eq(s.s("game_kind"),"classified")){
            d.pick(fields,"mode","接入方式",opts("managed","独立服务器 · 守护启停","platform","云面板启停 · 独立节点同步","mcsm","云面板 · 仅插件直连"));
            d.field(fields,"gamePort","游戏端口 UDP","number");d.input(fields,"gameRoot","游戏目录");
            for(String mode:new String[]{"save","setup"})d.button(eq(mode,"save")?"保存部署方式":"下载安装器",()->{
                post(path+"/deployment",obj("mode",fields.s("mode"),"gamePort",fields.n("gamePort"),"deployRevision",fields.at("deployRevision")),result->{
                    fields.put("deployRevision",result.at("revision"));
                    if(eq(mode,"setup"))ui.download(path+"/installer",obj("deployRevision",result.at("revision")),"Station-Setup.exe");else saved(result);
                });
            });
        }
        d.button("仅更换接入凭据",()->get("nodes/"+id+"/credential",current->{
            String target=eq(current.s("game_kind"),"classified")?eq(current.s("deploy_mode"),"mcsm")?"Station/direct.txt":"Station/secrets/server.token":"secrets/server.token";
            ui.confirm("更换接入凭据",s.s("name")+" 的旧凭据将立即失效。停服后替换 "+target+"，重启后检查连接。",()->ui.download("package",obj("serverId",id,"reissue",true,"credentialsOnly",true,"revision",current.at("revision"),"deployRevision",current.at("deploy_revision")),"Station-access-"+id+".zip"));
        }));
        d.button("更换凭据并下载完整包","danger",()->ui.confirm("重新签发接入凭据",s.s("name")+" 的旧凭据将失效。请妥善保存新配置，停服后替换。",()->{
            V b=obj("serverId",id,"reissue",true,"revision",s.at("credential_revision"),"deployRevision",fields.at("deployRevision"));
            if(eq(s.s("game_kind"),"classified"))b.put("instance",obj("mode",fields.s("mode"),"gameRoot",fields.s("gameRoot"),"gamePort",fields.n("gamePort")));
            ui.download("package",b,"Station-"+id+".zip");
        }));present(d);
    }
    private void bind(V data,V s){
        String path="v2/fleet/"+s.s("id")+"/desk";Block d=detail("连接 MCSManager");V b=obj("actor",data.s("actor"));
        d.input(b,"address","面板地址（包含 http:// 或 https://）");d.field(b,"key","API 密钥","secret");
        d.check(b,"allowHttp","同意使用 HTTP 明文传输密钥和数据，仅用于可信面板");
        d.button("查询实例","primary",()->discover(path,b,"",0));
        Block manual=d.group("手动绑定");manual.input(b,"daemon","节点 ID");manual.input(b,"instance","实例 ID");
        manual.button("验证并绑定",()->bindConfirm(path,b));
        if(s.b("mcsm"))action(d,"解除绑定",s.s("name"),path,obj("action","unbind","actor",data.s("actor")));
        present(d);
    }
    private void bindConfirm(String path,V b){
        ui.confirm("确认绑定",b.s("address")+"\n节点 "+b.s("daemon")+"\n实例 "+b.s("instance")+(b.b("allowHttp")?"\nHTTP 明文传输。":""),()->save(path,b.put("action","bind")));
    }
    private void discover(String path,V b,String node,int index){
        post(path,b.put("action",empty(node)?"discover":"nodeInstances").put("daemon",node).put("page",index),data->{
            Block d=detail("选择实例");d.text=data.s("warning");
            for(V n:data.arr("nodes"))if(n.b("available"))d.row(n.s("remark",n.s("daemon")),n.s("host")).button("查看实例",()->discover(path,b,n.s("daemon"),0));
            for(V r:data.arr("items"))d.row(r.s("name"),r.s("host")+" · "+r.s("instance")).button("绑定",()->bindConfirm(path,b.put("daemon",r.s("daemon")).put("instance",r.s("instance"))));
            if(data.b("more"))d.button("下一页",()->discover(path,b,node,index+1));present(d);
        });
    }
    private void desk(V data,V s,String op,String path,int index){
        String url="v2/fleet/"+s.s("id")+"/desk",actor=data.s("actor");
        post(url,obj("action",op,"actor",actor,"path",path,"page",index),r->{
            Block d=detail(eq(op,"info")?"实例状态":eq(op,"processes")?"主机进程":empty(path)?"文件管理":path);d.text=s.s("name");
            if(eq(op,"info")){
                d.line("进程 ID",r.s("pid","—"));d.line("状态",r.n("status")==3?"运行中":r.n("status")==0?"已停止":"正在切换");
                V actions=opts(r.b("auto")?"autoOff":"autoOn",r.b("auto")?"关闭开机启动":"开启开机启动",r.b("restart")?"restartOff":"restartOn",r.b("restart")?"关闭自动重启":"开启自动重启");
                if(r.n("status")==3)actions.put("restart","重启实例").put("stop","停止游戏").put("kill","结束实例进程");
                if(r.n("status")==0)actions.put("open","启动游戏");
                for(String key:actions.keys())action(d,actions.s(key),s.s("name")+" · 可能影响在线玩家",url,obj("actor",actor,"action",key,"stamp",r.at("stamp")));
            }else if(eq(op,"read")){
                if(r.has("hash")&&!V.match(path,".log")){
                    V b=obj("action","save","actor",actor,"path",path,"text",r.s("text"),"hash",r.s("hash"));
                    d.field(b,"text","文件内容","memo");action(d,"保存文件","覆盖 "+path,url,b);
                }else d.line("内容",r.s("text"));
            }else{
                for(V item:r.arr("items")){
                    boolean proc=eq(op,"processes");String child=(empty(path)?"":path+"/")+item.s("name");
                    Block row=d.row(item.s("name"),proc?"PID "+item.s("pid"):item.b("folder")?"目录":item.s("size")+" B");
                    if(!proc&&(item.b("folder")||item.b("readable")))row.button("打开",()->desk(data,s,item.b("folder")?"list":"read",child,0));
                }
                if(r.b("more")||r.b("hasMore"))d.button("下一页",()->desk(data,s,op,path,index+1));
            }present(d);
        });
    }
    private static String offerPrice(V p){
        int cents=p.n("cents");
        String scope=opts("server","单服","branch","分服组","owner","名下全部服","custom","自选 "+p.n("seats")+" 服").s(p.s("license"));
        return cents==0?"免费":"¥"+(cents/100)+"."+(cents%100<10?"0":"")+(cents%100)+" · "+scope;
    }
    private void developer(){
        get("developer",d->{
            Block screen=start();
            Block intro=screen.group(center()?"授权与审核":"我的订单");
            intro.line("提示",center()?"上架文件、AI 审核和收款密钥请在管理中心网页配置。":"由中心统一收款。到账后由中心管理员确认开通。");
            if(d.arr("orders").length==0)intro.line("订单","暂无订单");
            for(V o:d.arr("orders")){
                String id=o.s("id"),state=o.s("status");
                Block item=screen.group(o.s("name")+" · "+offerPrice(o));
                item.line("范围",o.s("label"));
                item.line("订单号",id.replace("-",""));
                item.line("状态",opts("pending","待支付","paid","已到账 · 待开通","active","已授权","revoked","已撤销","refunded","已退款","frozen","待核对").s(state,state));
                if(!center()&&eq(state,"pending"))item.button("复制付款链接","primary",()->post("developer",obj("action","checkout","id",id),r->ui.copy(r.s("url"))));
                if(center()){
                    item.line("交易号",o.s("trade","尚未到账"));
                    item.button("核对交易",()->save("developer",obj("action","check","id",id)));
                    if(eq(state,"paid"))item.button("确认开通","primary",()->ui.confirm("确认到账",o.s("name")+" · "+o.s("label")+" · "+offerPrice(o),()->save("developer",obj("action","activate","id",id))));
                }
            }
            if(!center()&&allowed("market"))intro.button("插件市场",()->open("market"));
            if(!center()&&d.arr("devs").length==0){
                V draft=new V();Block form=screen.group("申请开发者身份");
                form.input(draft,"name","团队或开发者名称");form.input(draft,"summary","开发方向与作品介绍");
                form.button("提交申请",()->save("developer",draft.put("action","apply")));
            }
            for(V dev:d.arr("devs")){
                Block row=screen.group(dev.s("display_name"));
                row.line("开发者",opts("pending","待审核","approved","已开通","rejected","已退回").s(dev.s("state")));
                row.line("申请说明",dev.s("summary"));if(!empty(dev.s("note")))row.line("意见",dev.s("note"));
                if(center()&&eq(dev.s("state"),"pending"))row.button("通过申请",()->ui.confirm("开通开发者身份",dev.s("display_name"),()->save("developer",obj("action","reviewDeveloper","id",dev.s("account_id"),"approve",true))));
            }
            for(V s:d.arr("submissions")){
                Block card=screen.group(s.s("name")+" · "+s.s("version"));
                card.line("审核状态",opts("approved","已上架","pending","待审核","withdrawn","已撤回","rejected","已退回").s(s.s("status")));
                if(!empty(s.s("note")))card.line("审核意见",s.s("note"));
                if(!empty(s.s("ai_report")))card.line("AI 初审",s.s("ai_report"));
            }
            for(V p:d.arr("products")){
                Block card=screen.group(p.s("name")+" · "+p.s("version"));
                card.line("定价",offerPrice(p));card.line("状态",p.b("published")?(p.b("recommended")?"已推荐":"已上架"):"已下架");
                card.line("统计",p.n("downloads")+" 次分发 · "+p.n("activated")+" 笔授权");
            }
            show(screen);
        });
    }
    private void purchase(Block card,V catalog,V product,V server){
        V store=catalog.sub("store"),methods=new V();
        for(String k:new String[]{"alipay","wxpay","qqpay"})if(!eq(store.s("method"),store.s("method").replace(k,"")))methods.put(k,opts("alipay","支付宝","wxpay","微信支付","qqpay","QQ 钱包").s(k));
        if(methods.keys().length==0){card.line("提示","中心暂未开放该渠道");return;}
        V order=obj("action","order","plugin",product.s("plugin"),"server",server.s("id"),"revision",product.n("revision"));
        if(!empty(store.s("note")))card.line("付款说明",store.s("note"));
        card.pick(order,"method","支付方式",methods);
        V options=new V();
        if(eq(product.s("license"),"custom")){
            for(V s:catalog.arr("servers"))if(!eq(s.s("id"),server.s("id"))&&!product.sub("allowed").contains(s.s("id")))options.put(s.s("id"),s.s("name"));
            card.line("自选服","含本服，再选择 "+(product.n("seats")-1)+" 服");
        }
        V selected=checks(card,V.array(),options);
        card.button("创建订单","primary",()->ui.confirm("中心收款 · 人工开通",product.s("name")+" · "+offerPrice(product)+" · "+server.s("name"),()->post("developer",order.put("servers",select(selected,options)),r->open("developer"))));
    }
    private void extension(Block screen,V catalog,V product){
        Block head=screen.group((product.b("recommended")?"推荐 · ":"")+product.s("name")+" "+product.s("version"));
        head.line("说明",product.s("description"));head.line("授权",offerPrice(product));
        if(!product.b("management"))head.line("使用","无需管理后台，停服解压后重启加载。");
        for(V server:catalog.arr("servers")){
            String id=server.s("id"),plugin=product.s("plugin");
            Block row=head.group(server.s("name"));
            if(!product.sub("allowed").contains(id)){purchase(row,catalog,product,server);continue;}
            row.button("下载安装包",()->ui.download("developer",obj("action","package","plugin",plugin,"server",id),"Station-"+plugin+"-"+id+".zip"));
            if(product.b("management"))row.button("打开管理页",()->post("developer",obj("action","page","plugin",plugin,"server",id,"platform",V.platform()),r->{
                Block panel=start();V view=r.sub("page");Block body=panel.group(view.s("title"));
                for(V section:view.arr("blocks"))body.line(section.s("title"),section.s("text"));
                for(V group:r.arr("groups")){
                    Block form=panel.group(group.s("name"));V permissions=new V();
                    for(V perm:r.arr("permissions"))permissions.put(perm.s("id"),perm.s("name"));
                    V sets=checks(form,group.sub("permissions"),permissions);
                    form.button("保存权限",()->save("developer",obj("action","permissions","plugin",plugin,"server",id,"group",group.s("id"),"permissions",select(sets,permissions))));
                }
                body.button("返回市场",()->open("market"));show(panel);
            }));
        }
    }
    private void market(){
        get("market",catalog->{
            Block screen=start();
            for(V entry:catalog.arr("pages")){
                Block card=screen.group(entry.s("name")+" · "+entry.s("server"));
                V view=entry.sub("pages").sub(V.platform());
                card.line("管理页",view.s("title"));
                for(V section:view.arr("blocks"))card.line(section.s("title"),section.s("text"));
            }
            if(catalog.arr("pages").length>0&&catalog.arr("servers").length==0){show(screen);return;}
            if(catalog.arr("plugins").length==0&&catalog.arr("offers").length==0){
                screen.text="暂无通过校验的插件";show(screen);return;
            }
            V voice=new V();boolean after=false;
            if(catalog.b("owner")){
                screen.button("我的订单",()->open("developer"));
                for(V offer:catalog.arr("offers")){
                    if(eq(offer.s("plugin"),"voice")){voice=offer;after=true;}
                    else if(!after)extension(screen,catalog,offer);
                }
            }
            if(catalog.arr("plugins").length>0&&(!catalog.has("visible")||catalog.b("visible")||!catalog.b("owner"))){
            V plugin=catalog.arr("plugins")[0];
            Block head=screen.group(plugin.s("name")+"  "+plugin.s("version"));
            head.line("说明",plugin.s("description"));
            if(voice.has("plugin"))head.line("授权",(voice.b("recommended")?"推荐 · ":"")+offerPrice(voice));
            boolean manage=catalog.b("owner");
            if(catalog.arr("servers").length==0)screen.group("暂无获授权的插件").line("联系服主","请确认游戏服已安装插件，并为你的管理组开启查看权限。");
            for(V server:catalog.arr("servers")){
                String id=server.s("id"),name=server.s("name");
                Block row=screen.group(name);
                boolean active=server.b("connected"),installed=server.b("installed");
                String state=active?"在线 · "+server.n("listeners")+" 人已连接":installed?"已安装 · 暂未连接":"尚未启用";
                if(!active)state=opts("downloaded","已生成安装包，等待接入","written","文件已写入，重启游戏服后生效","failed","操作失败，检查文件权限","timeout","未收到执行结果，请核对本机文件","disabled","已停用","removed","已移除").s(server.s("result"),state);
                if(server.b("pending"))state=eq(server.s("operation"),"uninstall")?"等待卸载回执":"等待安装回执";
                row.line("状态",state);
                if(server.b("pending"))continue;
                boolean permitted=!server.has("allowed")||server.b("allowed");
                if(manage&&!permitted)purchase(row,catalog,voice,server);
                if(installed&&permitted)row.button("打开管理页","primary",()->get("market/voice/"+id+"/"+V.platform(),r->marketPage(catalog,server,r)));
                if(manage){
                    boolean auto=server.b("automatic");
                    if(permitted&&auto&&!active&&!eq(server.s("result"),"written"))row.button("自动安装",()->ui.confirm("安装到 "+name,"写入游戏服和接收插件文件。下次重启游戏服后加载。",()->save("market",obj("plugin","voice","server",id,"action","install"))));
                    if(permitted&&(!auto||!active))row.button("下载安装包",()->ui.confirm("下载 "+name+" 专用包","仅解压到这台游戏服根目录。请在 24 小时内完成接入，不要把含凭据的压缩包发给玩家。",()->ui.download("market",obj("action","download","plugin","voice","server",id),"Station-Voice-"+id+".zip")));
                    if(auto&&(server.b("present")||installed))row.button("卸载","danger",()->ui.confirm("卸载 "+name+" 的插件","将删除此服插件文件并清空授权，重启游戏服后完成卸载。",()->save("market",obj("action","uninstall","plugin","voice","server",id))));
                    else if(installed||eq(server.s("result"),"downloaded"))row.button("停用","danger",()->ui.confirm("停用 "+name+" 的插件","立即撤销授权。无写入权限时需在游戏服手动移除文件。",()->save("market",obj("action","disable","plugin","voice","server",id))));
                }
            }
            }
            after=false;
            if(catalog.b("owner"))for(V offer:catalog.arr("offers")){
                if(eq(offer.s("plugin"),"voice"))after=true;
                else if(after)extension(screen,catalog,offer);
            }
            show(screen);
        });
    }
    private void marketPage(V catalog,V server,V response){
        V plugin=catalog.arr("plugins")[0];
        String raw=response.s("raw");
        V view=V.parse(raw);
        if(!eq(V.hash(raw),catalog.sub("hashes").s(V.platform()))||!eq(view.s("plugin"),"voice")||view.n("schema")!=1||
           !eq(view.s("version"),plugin.s("version"))||!eq(view.s("platform"),V.platform())){
            ui.message("管理页版本或校验不一致，请刷新插件市场");return;
        }
        Block panel=detail(view.s("title")+" · "+server.s("name"));
        panel.text=view.s("hint");
        V labels=new V();
        for(V widget:view.arr("blocks"))if(response.sub("grants").contains(widget.s("permission")))labels.put(widget.s("type"),widget.s("title"));
        Block body=panel.group("广播");
        V range=opts("single","当前服 · "+server.s("name"));
        if(!empty(server.s("branch")))range.put("group","同组 · "+server.s("branch_name"));
        range.put("all","全部已授权、可接收的服");
        body.line("多服广播","仅包含打开此页时有对应权限、已连接且有接收者的服。更换目标前请先刷新。");
        V field=obj("range","single");
        body.pick(field,"range",labels.s("targets"),range);
        Block audio=body.add("voice",view.s("title"),view.s("layout"));
        audio.data=obj("server",server,"scope",field,"labels",labels,"servers",catalog.sub("servers"));
        if(catalog.b("owner")){
            Block groups=panel.group("管理组权限");
            if(response.arr("groups").length==0)groups.line("暂无管理组","请先分配游戏服");
            for(V group:response.arr("groups"))groups.button(group.s("name")+" · "+group.arr("permissions").length+" 项",()->{
                Block sheet=detail(group.s("name"));
                V permissions=names(plugin.arr("permissions"),"id","name");
                V selected=checks(sheet.group(server.s("name")),group.sub("permissions"),permissions);
                sheet.button("保存权限","primary",()->save("market",obj("action","grant","plugin","voice","server",server.s("id"),"group",group.s("id"),"permissions",select(selected,permissions))));
                present(sheet);
            });
        }
        present(panel);
    }
    public static V voiceTargets(V context){
        V source=context.sub("server"),ids=V.array();
        String range=context.sub("scope").s("range");
        for(V s:context.arr("servers")){
            if(!s.b("installed"))continue;
            if(eq(range,"all")||eq(range,"group")&&!empty(source.s("branch"))&&eq(s.s("branch"),source.s("branch"))||eq(s.s("id"),source.s("id")))ids.add(s.s("id"));
        }
        return obj("server",source.s("id"),"servers",ids);
    }
    public static V voiceRecipients(V context,String mode){
        V target=voiceTargets(context);
        if(eq(context.sub("scope").s("range"),"single"))return target;
        V ids=V.array();
        for(V server:context.arr("servers")){
            if(target.sub("servers").contains(server.s("id"))&&server.b("connected")&&server.n("listeners")>0&&
                !server.b("pending")&&server.sub("grants").contains(mode))ids.add(server.s("id"));
        }
        if(ids.all().length==0)return null;
        return obj("server",ids.all()[0].val(),"servers",ids);
    }
    public static String voiceStatus(V context,V result){
        String text="";
        for(V row:result.arr("rows"))for(V server:context.arr("servers"))if(eq(row.s("id"),server.s("id"))){
            text+=(empty(text)?"":"\n")+server.s("name")+" · "+(!row.b("connected")?"插件离线":row.n("listeners")+" 人可接收"+(row.b("active")?" · "+row.n("started")+" 人已开始播放":""));
        }
        return empty(text)?"暂无接收信息":text;
    }

}
