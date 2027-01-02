// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
window.StationDeveloper=(()=>{
 const route='/workspace/admin/developer',root=el('developer');
 const call=body=>api(route,body),money=v=>v?'¥'+(v/100).toFixed(2):'免费';
 const scopes={server:'单个逻辑服',branch:'当前分服组',owner:'服主名下全部服',custom:'自选多服'};
 const methods={alipay:'支付宝',wxpay:'微信支付',qqpay:'QQ 钱包'};
 const states={pending:'待审核',approved:'已通过',withdrawn:'已撤回',rejected:'已退回',paid:'已到账 · 待开通',active:'已授权',revoked:'已撤销',refunded:'已退款',frozen:'冻结待核对'};
 const describe=p=>p.cents?money(p.cents)+' / '+(p.license==='custom'?'自选 '+p.seats+' 服':scopes[p.license]):'免费';
 let epoch=0,current='',model=null;
 const add=(p,t,txt='',cls='')=>{const n=document.createElement(t);n.className=cls;n.textContent=txt??'';p.append(n);return n};
 const div=(p,cls='dev-stack')=>add(p,'div','',cls),line=p=>div(p,'dev-line'),hint=(p,s)=>add(p,'p',s,'dev-muted');
 function panel(p,title,meta=''){
    const box=div(p,'surface dev-panel'),head=div(box,'dev-head');add(head,'h3',title);
    if(meta)add(head,'span',meta,'dev-tag');return box;
 }
 function button(p,label,fn,css='secondary'){
    const n=add(p,'button',label,css);n.type='button';
    n.onclick=async()=>{if(n.disabled)return;n.disabled=true;const status=n.closest('.dev-panel')?.querySelector('.dev-error');if(status)status.remove();
        try{await fn()}catch(e){const box=n.closest('.dev-panel')||p;add(box,'p',e.message,'dev-error').setAttribute('role','alert')}
        finally{n.disabled=false}};
    return n;
 }
 function field(p,label,type='text',value='',limit=100){
    const l=add(p,'label',label),i=add(l,type==='textarea'?'textarea':'input');if(type!=='textarea')i.type=type;
    if(type==='checkbox'){i.checked=Boolean(value);l.className='dev-check';l.prepend(i)}
    else if(type!=='file'){i.value=value??'';i.maxLength=limit}
    return i;
 }
 function pick(p,label,options,value){
    const n=add(add(p,'label',label),'select');for(const [k,v] of Object.entries(options))n.add(new Option(v,k));if(value)n.value=value;return n;
 }
 function choices(p,labels,selected=[]){
    const inputs=Object.entries(labels).map(([k,label])=>[k,field(p,label,'checkbox',selected.includes(k))]);
    return ()=>inputs.filter(([,i])=>i.checked).map(([k])=>k)
 }
 function required(i){if(!i.value.trim()){i.focus();throw Error('请填写'+i.parentElement.firstChild.textContent)}return i.value.trim()}
 async function upload(i){
    const f=i.files?.[0];if(!f||!f.size||f.size>2097152)throw Error('请选择不超过 2 MiB 的文件');
    const reader=new FileReader();return new Promise((resolve,reject)=>{reader.onload=()=>resolve(reader.result.split(',')[1]);reader.onerror=()=>reject(Error('文件读取失败'));reader.readAsDataURL(f)});
 }
 async function download(data){
    const res=await fetch(route,{method:'POST',headers:{'Content-Type':'application/json','X-Station-Workspace':'1'},body:JSON.stringify(data)});
    if(!res.ok||!res.headers.get('Content-Type')?.includes('application/zip'))throw Error((await res.json().catch(()=>({}))).error||'无法下载');
    const a=document.createElement('a');a.href=URL.createObjectURL(await res.blob());a.download=data.action==='source'?'source-'+data.id+'.zip':data.plugin+'-'+data.server+'.zip';a.click();setTimeout(()=>URL.revokeObjectURL(a.href),60000);
 }
 function pricing(parent,p={}){
    const bar=div(parent,'dev-grid');const mode=pick(bar,'收费模式',{free:'免费',paid:'付费'},p.cents?'paid':'free');
    const price=field(bar,'价格（元）','text',p.cents?(p.cents/100).toFixed(2):'',9);price.inputMode='decimal';
    const license=pick(bar,'授权范围',scopes,p.license),count=field(bar,'自选服数量（1–100）','number',p.seats||2);
    const update=()=>{for(const n of [price,license])n.parentElement.hidden=mode.value==='free';count.parentElement.hidden=mode.value==='free'||license.value!=='custom'};
    mode.onchange=license.onchange=update;update();
    return ()=>{
        if(mode.value==='free')return {cents:0,license:'server',seats:1};
        if(!/^\d{1,6}(\.\d{1,2})?$/.test(price.value)||Number(price.value)<=0)throw Error('请输入正数价格，最多两位小数');
        return {cents:Math.round(Number(price.value)*100),license:license.value,seats:Number(count.value)};
    }
 }
 function close(){epoch++;current='';model=null;root?.replaceChildren()}
 async function open(tab=current,notice=''){
    const token=++epoch;const data=await call();if(token!==epoch)return;model=data;
    const d=data.devs[0],reviewCount=data.submissions.filter(s=>s.status==='pending').length;
    const pending=data.orders.filter(o=>o.status==='paid').length;
    const tabs=data.platform?{products:'上架管理',authors:'开发者申请',review:'插件审核'+(reviewCount?' · '+reviewCount:''),orders:'授权订单'+(pending?' · '+pending:''),pay:'收款设置'}:
        {orders:'我的订单',products:'我的插件',submit:d?.state==='approved'?'提交版本':'开发者申请',review:'提交记录'};
    current=Object.hasOwn(tabs,tab)?tab:Object.keys(tabs)[0];
    root.replaceChildren();const bar=div(root,'dev-tabs');for(const [key,name] of Object.entries(tabs))button(bar,name,()=>open(key),key===current?'primary':'secondary').setAttribute('aria-pressed',String(key===current));
    if(notice)add(root,'p',notice,'dev-notice').setAttribute('role','status');
    const main=div(root);
    const draw={products,authors,submit,review,orders,pay};draw[current](main,data)
 }
 const save=async(body,msg='已保存',tab=current)=>{await call(body);await open(tab,msg)};
 function products(p,m){
    if(!m.products.length){const box=panel(p,'还没有上架的插件');hint(box,'通过审核后，这里会显示下载次数、授权和版本。');if(!m.platform)button(line(box),'开始提交',()=>open('submit'),'primary');return}
    for(const r of m.products){
        const card=panel(p,r.name+' · '+r.version,r.published?(r.recommended?'推荐 · '+r.position:'已上架'):'已下架');
        hint(card,[describe(r),r.management?'有管理页':'无需管理后台',r.downloads+' 次分发',r.activated+' 笔有效授权'].join('　'));
        if(!m.platform)continue;
        const form=add(card,'details');add(form,'summary','定价、推荐和上架状态');
        const box=div(form),read=pricing(box,r),bar=line(box);
        const active=field(bar,'在市场展示','checkbox',r.published),pin=field(bar,'优先推荐','checkbox',r.recommended),pos=field(bar,'展示顺序（小的在前）','number',r.position);
        hint(box,'改价只影响新订单。免费改付费后，尚无授权的服需先购买。');
        button(line(box),'保存商品',()=>{let data=read();if((data.cents!==r.cents||active.checked!==r.published)&&!confirm('确认变更 '+r.name+' 的价格或上架状态？'))return;
            return save({action:'listing',plugin:r.plugin,revision:r.revision,...data,published:active.checked,recommended:pin.checked,position:Number(pos.value)})},'primary')
    }
 }
 function authors(p,m){
    if(!m.devs.length)hint(p,'暂时没有开发者申请。');
    for(const d of m.devs){
        const box=panel(p,d.display_name,states[d.state]);add(box,'p',d.summary);hint(box,'开发者编号 '+d.account_id);
        if(d.state==='pending'){const note=field(box,'审核意见（退回时必填）','text','',300),bar=line(box);
            for(const approve of [true,false])button(bar,approve?'通过申请':'退回修改',()=>save({action:'reviewDeveloper',id:d.account_id,note:note.value,approve},'申请已处理'),approve?'primary':'secondary')
        }else if(d.note)hint(box,d.note)
    }
 }
 function submit(p,m){
    const d=m.devs[0];
    if(d?.state!=='approved'){
        const box=panel(p,'申请开发者身份',d?states[d.state]:'首次申请');
        if(d?.note)hint(box,'上次审核意见 · '+d.note);
        if(d?.state==='pending'){hint(box,'中心正在审核你的申请，审核通过后即可提交插件。');return}
        const name=field(box,'开发者或团队名称','text',d?.display_name,40),summary=field(box,'开发方向与作品介绍','textarea',d?.summary,400);
        button(line(box),'提交申请',()=>save({action:'apply',name:required(name),summary:required(summary)},'已提交申请'),'primary');return;
    }
    const box=panel(p,'提交插件版本',d.display_name);
    if(!m.storage){hint(box,'中心暂未配置源码加密存储，请联系中心管理员。');return}
    const grid=div(box,'dev-grid'),name=field(grid,'插件名称','text','',50),plugin=field(grid,'插件标识','text','',40),version=field(grid,'版本号','text','1.0.0',24);
    plugin.placeholder='例如 role-pack';
    const description=field(box,'功能介绍与版本说明','textarea','',500),read=pricing(box);
    const noPage=field(line(box),'无需管理后台（角色、皮肤等）','checkbox');
    const desc=hint(box,'');noPage.onchange=()=>{desc.textContent=noPage.checked?'plugin.json 设置 management 为 false。无需提交权限和管理页。':'请提供权限声明和 web.json、android.json、windows.json 三端管理页。'};noPage.onchange();
    const file=field(box,'源码 ZIP · 上限 2 MiB','file');file.accept='.zip';
    hint(box,'根目录需含 plugin.json 和 C# 源码，勿含凭据。源码加密归档，作者和中心审核管理员可读。AI 初审只接收商品信息和权限说明。');
    const bar=line(box);
    for(const validate of [true,false])button(bar,validate?'校验插件包':'提交审核',async()=>{
        const body={action:'submit',plugin:required(plugin),name:required(name),version:required(version),description:required(description),...read(),noPage:noPage.checked,validate,file:await upload(file)};
        if(validate){await call(body);box.querySelector('.dev-notice')?.remove();add(box,'p','文件结构校验通过，尚未提交。','dev-notice')}
        else await save(body,'已进入审核队列','review')
    },validate?'secondary':'primary');
 }
 function review(p,m){
    const toolbar=line(p),list=div(p);
    let view='queue';const tabs=m.platform?{queue:'提交审核',skip:'免审白名单',ai:'AI 审核配置',audit:'审核密钥与审计'}:{queue:'版本记录'};
    const show=key=>{view=key;toolbar.replaceChildren();list.replaceChildren();
        if(m.platform)for(const [id,title] of Object.entries(tabs))button(toolbar,title,()=>show(id),id===view?'primary':'secondary');
        if(key!=='queue'){({skip,ai,audit})[key](list,m);return}
        const options={all:'全部提交'};for(const state of ['pending','approved','rejected','withdrawn'])options[state]=states[state]+' · '+m.submissions.filter(r=>r.status===state).length;
        const filter=pick(line(list),'审核状态',options,'all'),rows=div(list);
        filter.onchange=()=>{
            rows.replaceChildren();
            for(const r of m.submissions.filter(x=>filter.value==='all'||filter.value===x.status)){
                const box=panel(rows,r.name+' · '+r.version,states[r.status]);
                hint(box,[r.display_name,r.plugin,describe(r),r.management?'有管理页':'无需管理后台'].join('　'));add(box,'p',r.description);
                if(r.ai_report)hint(box,'AI 初审 · '+r.ai_report);
                if(r.note)hint(box,'审核意见 · '+r.note);
                const bar=line(box);
                button(bar,'下载源码',()=>download({action:'source',id:r.id}));
                if(r.status!=='pending')continue;
                if(!m.platform){button(bar,'撤回提交',()=>confirm('撤回该版本？')&&save({action:'withdraw',id:r.id},'已撤回'));continue}
                button(bar,'运行 AI 初审',async()=>{const res=await call({action:'runAI',id:r.id});await open('review',res.report)});
                const note=field(box,'审核意见（退回时必填）','text','',300);
                const file=field(box,'已独立审核的 Station.Addon.'+r.plugin+'.dll','file');file.accept='.dll';
                hint(box,'源码摘要 '+r.digest);
                const controls=line(box);
                button(controls,'通过并上架',async()=>{const data=await upload(file);if(confirm('确认已核对源码和发布文件，发布 '+r.name+' '+r.version+'？'))await save({action:'review',id:r.id,approve:true,note:note.value,file:data},'已上架')},'primary');
                button(controls,'退回修改',()=>save({action:'review',id:r.id,approve:false,note:required(note)},'已退回'));
            }
            if(!rows.children.length)hint(rows,'该状态下暂无提交。');
        };filter.onchange()
    };show(view);
 }
 function skip(p,m){
    const box=panel(p,'跳过 AI 初审');hint(box,'白名单仅跳过自动初审，每次发布仍需中心核准。');
    const bar=div(box,'dev-grid'),kind=pick(bar,'适用对象',{plugin:'插件',author:'开发者'}),value=field(bar,'插件标识 / 开发者编号'),note=field(bar,'原因','text','',300);
    button(line(box),'加入白名单',()=>save({action:'skip',kind:kind.value,value:required(value),note:required(note)},'白名单已更新'));
    for(const row of m.review.skip){
        const a=line(box);add(a,'span',(row.kind==='author'?'开发者 ':'插件 ')+row.value+' · '+row.reason);
        button(a,'移除',()=>save({action:'skip',kind:row.kind,value:row.value,remove:true}))
    }
 }
 function ai(p,m){
    const cfg=m.review.config,box=panel(p,'模型与审核策略',cfg.configured?'密钥已配置':'尚未配置');
    hint(box,'只发送插件介绍、收费和权限声明，不上传源码。AI 无法直接上架，故障时保留人工审核。');
    const enabled=field(line(box),'开启新版本 AI 初审','checkbox',cfg.enabled),grid=div(box,'dev-grid');
    const provider=pick(grid,'服务商',{qwen:'通义千问',deepseek:'DeepSeek',openai:'OpenAI'},cfg.provider);
    const model=field(grid,'模型','text',cfg.model),timeout=field(grid,'请求超时（秒）','number',cfg.timeout_seconds);
    const endpoint=hint(box,'');provider.onchange=()=>{endpoint.textContent=m.review.providers[provider.value]};provider.onchange();
    const key=secret(box,'审核 API 密钥',cfg.configured),reject=field(line(box),'AI 明确拒绝时自动退回','checkbox',cfg.auto_reject);
    const prompt=field(box,'附加审核规则（选填）','textarea',cfg.prompt,1800);
    const bar=line(box);
    button(bar,'保存审核设置',()=>save({action:'ai',revision:cfg.revision,enabled:enabled.checked,provider:provider.value,model:required(model),timeout:Number(timeout.value),key:key.value,reject:reject.checked,prompt:prompt.value}),'primary');
    button(bar,'用已保存配置测试',async()=>{const res=await call({action:'testAI'});hint(box,res.report)});
 }
 function audit(p,m){
    const box=panel(p,'审核密钥与审计',m.review.config.configured?'已配置':'未配置');
    hint(box,'模型密钥在「AI 审核配置」内替换，保存后不回显。以下为最近 60 次市场操作。');
    for(const r of m.review.logs){const line=div(box,'dev-log');add(line,'time',new Date(r.created_at).toLocaleString());add(line,'span',r.operation);add(line,'span',r.target)}
 }
 function secret(box,title,configured){
    const i=field(box,title,'password','',8192);i.autocomplete='new-password';i.placeholder=configured?'已配置，留空保持不变':'仅在首次配置或替换时填写';return i
 }
 function pay(p,m){
    const cfg=m.pay,box=panel(p,'中心统一收款',cfg.enabled?'收款已开启':'未启用');
    if(!m.storage)hint(box,'请先配置站点目录外的 Station:PanelKeys，未配置时无法保存密钥。');
    const enabled=field(line(box),'开启在线支付','checkbox',cfg.enabled);
    const grid=div(box,'dev-grid'),merchant=field(grid,'商户 ID','text',cfg.merchant,18);
    const address=field(grid,'V2 接口地址','text',cfg.gateway);address.readOnly=true;
    hint(box,'异步通知　'+(cfg.origin?cfg.origin+'/market/pay/notify':'尚未设置 HTTPS 公网地址'));
    hint(box,'支付返回　'+(cfg.origin?cfg.origin+'/market/pay/return':'尚未设置 HTTPS 公网地址'));
    const privateKey=secret(box,'商户私钥 · PKCS#8',cfg.client),platformKey=secret(box,'平台公钥 · SPKI',cfg.platform);
    if(cfg.client)hint(box,'商户公钥指纹 '+cfg.client+'　平台公钥指纹 '+cfg.platform);
    add(box,'h4','可用支付方式');const channels=choices(line(box),methods,cfg.method.split(','));
    const note=field(box,'付款说明（对服主可见）','textarea',cfg.note,300);
    hint(box,'到账后需中心管理员在「授权订单」中确认开通。关闭在线支付不影响处理已有订单。');
    button(line(box),'保存收款设置',async()=>{
        if(!channels().length)throw Error('请至少选择一个支付方式');
        await save({action:'settings',enabled:enabled.checked,merchant:merchant.value.trim(),method:channels().join(','),privateKey:privateKey.value.trim(),platformKey:platformKey.value.trim(),note:note.value,revision:cfg.revision},'收款配置已更新')
    },'primary')
 }
 function orders(p,m){
    const bar=line(p),filter=pick(bar,'订单状态',{all:'全部订单',pending:'待付款',paid:'待中心开通',active:'已授权',revoked:'已撤销',refunded:'已退款',frozen:'冻结待核对'});
    const search=field(bar,'搜索订单号、服名或插件'),list=div(p);
    if(!m.platform)button(bar,'前往插件市场',()=>openScreen('market'));
    filter.onchange=search.oninput=()=>{
        list.replaceChildren();
        for(const r of m.orders.filter(o=>(filter.value==='all'||o.status===filter.value)&&[o.id,o.name,o.label,o.workspace,o.trade].join(' ').toLowerCase().includes(search.value.trim().toLowerCase()))){
            const box=panel(list,r.name+' · '+money(r.cents),r.status==='pending'?'待付款':states[r.status]);
            add(box,'p',r.workspace+'　'+r.label);hint(box,methods[r.method]+'　'+new Date(r.created).toLocaleString()+'　订单号 '+r.id.replaceAll('-',''));
            if(r.trade)hint(box,'平台交易号 '+r.trade);if(r.note)hint(box,r.note);
            const controls=line(box);
            if(!m.platform){
                if(r.status==='pending')button(controls,'去付款',()=>checkout(r.id),'primary');
                if(r.status==='paid')hint(box,'平台已确认到账，中心管理员开通后即可安装。');
                if(r.status==='active')button(controls,'打开插件市场',()=>openScreen('market'));
            }else{
                button(controls,'向平台查单',()=>save({action:'check',id:r.id},'已核对平台状态'));
                if(r.status==='paid')button(controls,'确认开通',()=>confirm('确认已收到 '+money(r.cents)+'，为 '+r.label+' 开通 '+r.name+'？')&&save({action:'activate',id:r.id},'已开通授权'),'primary');
                if(r.status==='active')button(controls,'撤销授权',()=>{const note=prompt('撤销后不能继续下载。本操作不会发起退款。请填写原因');if(note?.trim())return save({action:'revoke',id:r.id,note},'已撤销授权')})
            }
        }
        if(!list.children.length)hint(list,'暂无匹配的订单。');
    };filter.onchange()
 }
 async function checkout(id){
    const res=await call({action:'checkout',id});const form=document.createElement('form');
    if(res.action!=='https://bbs.sg65.cn/api/pay/submit')throw Error('请检查支付接口');
    form.action=res.action;form.method='post';
    for(const [name,v] of Object.entries(res.fields)){const i=add(form,'input');i.type='hidden';i.name=name;i.value=v}
    document.body.append(form);form.submit();form.remove();
 }
 function buy(card,offer,server,market){
    const box=div(card,'dev-panel dev-stack');
    if(offer.license==='owner')hint(box,'包含名下现有与后续接入的服。');
    if(!market.store){hint(box,'中心暂未开放在线收款。');return}
    if(offer.license==='branch'&&!server.branch){hint(box,'本服未加入已启用的分服组。');return}
    if(offer.license==='branch')hint(box,'分服组　'+server.branch_name);
    let selected=()=>[server.id];
    if(offer.license==='custom'){
        hint(box,'含当前服，请再选择 '+(offer.seats-1)+' 服。');
        const extra=choices(line(box),Object.fromEntries(market.servers.filter(x=>x.id!==server.id&&!offer.allowed.includes(x.id)).map(x=>[x.id,x.name])));
        selected=()=>[server.id,...extra()];
    }
    const method=pick(line(box),'支付方式',Object.fromEntries(market.store.method.split(',').map(k=>[k,methods[k]])));
    if(market.store.note)hint(box,market.store.note);hint(box,'由中心统一收款，到账后由管理员确认开通。');
    button(line(box),'创建订单 · '+money(offer.cents),async()=>{
        const servers=selected();if(offer.license==='custom'&&servers.length!==offer.seats)throw Error('请按授权数量选服');
        const res=await call({action:'order',plugin:offer.plugin,server:server.id,servers,method:method.value,revision:offer.revision});
        if(res.id)await openScreen('developer')
    },'primary')
 }
 function offer(p,r,server,market){
    const box=panel(p,r.name+' · '+r.version,(r.recommended?'推荐 · ':'')+describe(r));
    add(box,'p',r.description);hint(box,r.management?'提供管理页 · 手动安装':'安装后由游戏加载 · 无需管理后台');
    if(!r.allowed.includes(server.id)){if(r.published)buy(box,r,server,market);return}
    const bar=line(box),target={server:server.id,plugin:r.plugin};
    button(bar,'下载安装包',()=>download({...target,action:'package'}),'primary');
    const area=div(box);
    if(r.management)button(bar,'打开管理页',async()=>{
        const {page,groups,permissions}=await call({...target,action:'page',platform:'web'});
        area.replaceChildren();add(area,'h4',page.title);
        for(const b of page.blocks){add(area,'strong',b.title);add(area,'p',b.text)}
        for(const g of groups){const form=add(area,'details');add(form,'summary',g.name);
           const get=choices(line(form),Object.fromEntries(permissions.map(x=>[x.id,x.name])),g.permissions);
           button(line(form),'保存权限',async()=>{await call({...target,group:g.id,action:'permissions',permissions:get()});hint(form,'已保存')})}
    });
    hint(box,'停服后解压到游戏根目录，重启加载。移除时请停服并删除 Plugins/Station.Addon.'+r.plugin+'.dll。');
 }
 return {open,close,buy,offer,describe}
})();
