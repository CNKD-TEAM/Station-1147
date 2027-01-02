// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
if(window.StationLocal||new URL(location.href).searchParams.get('client')==='app'){
    for(const link of document.querySelectorAll('[data-download]'))link.hidden=true;
}

const el = id => document.getElementById(id);
const value = id => el(id).value.trim();
const set = (id,text) => { el(id).textContent=text; };
const params = new URL(location.href).searchParams;

const screens=StationPortal.screens;
const actions = {
    live:['查看和管理在线玩家','live'], penalties:['处罚登记与记录','penalties'],
    warnings:['警告记录','warnings'], audit:['审查审计','audit'],
    rules:['警告处置规则','rules'], proposals:['全局封禁提案','proposals']
};
const initialPage=params.get('page');
const state = { role:'owner', signup:false, recovering:false, challenge:null, view:null,
    active:Object.hasOwn(screens,initialPage)?initialPage:'home', generation:0 };
const permissionLabels={
    'live.read':'查看在线玩家','live.broadcast':'文字广播','live.kick':'移出玩家','live.teleport':'传送玩家',
    'penalty.read':'查看本服处罚与玩家档案','warning.read':'查看警告','warning.issue':'下发警告','warning.revoke':'撤销警告',
    'ban.issue':'执行本服封禁','ban.revoke':'解除本服封禁','ban.sync':'合作组联动（还需相应的封禁或解封权限）','audit.read':'查看审计和游戏事件','audit.export':'导出审计',
    'rule.read':'查看规则和处置回执','rule.edit':'编辑警告规则','template.edit':'编辑预设理由模板',
    'appeal.submit':'代玩家提交全局封禁申诉、查看本人提交结果',
    'proposal.read':'查看本人提案','proposal.submit':'提交全局封禁提案',
    'member.moderate':'管理等级低于自己的成员（需同时拥有具体操作权）',
    'member.override':'无视原生管理员保护（仅授予高管，仍需对应操作权限）',
    'native.panel':'游戏管理面板（须同时设置游戏身份组）','native.reserved':'游戏预留入服位',
    'native.giveitem':'游戏发放物品','native.forceclass':'游戏更改角色','native.other':'游戏其他原生操作'
};
const legacyPermissions={live:['live.read','live.broadcast','live.kick','live.teleport'],
    penalties:['penalty.read','warning.issue','warning.revoke','ban.issue','ban.revoke'],warnings:['warning.read'],
    audit:['audit.read','audit.export'],rules:['rule.read','rule.edit','template.edit'],proposals:['proposal.read','proposal.submit']};
const has=(...keys)=>keys.some(key=>state.view?.granted.includes(key));
const loginNames = {platform:'中心管理与运维', owner:'服主', member:'管理成员'};
let siteProfile={passwordMinimum:8,ownerRegistration:true,memberRegistration:true,captcha:{}};
let capToken=null;
let recoveryToken=null;

async function api(path,data,signal) {
    const timeout=AbortSignal.timeout(data?.screenshots||data?.action==='submit'||data?.action==='runAI'||data?.action==='testAI'?120000:15000);
    const response=await fetch(path,{
        method:data===undefined?'GET':'POST',credentials:'same-origin',
        headers:{'X-Station-Workspace':'1','Content-Type':'application/json'},
        body:data===undefined?undefined:JSON.stringify(data),
        signal:signal?AbortSignal.any([signal,timeout]):timeout
    }).catch(error=>{
        if(signal?.aborted)throw error;
        if(error.name==='TimeoutError'||error.name==='AbortError')throw Error('连接中心超时，请检查网络后重试。');
        if(error instanceof TypeError)throw Error('无法连接管理中心，请检查网络和中心地址。');
        throw error;
    });
    if(response.status===204)return null;
    const body=await response.json().catch(()=>null);
    if(!response.ok){
        const error=Error(body?.error || ({401:'请登录或检查账号信息',403:'当前账号没有此操作权限',429:'操作太频繁，请稍后重试'}[response.status]) || '请求失败');
        error.status=response.status;
        error.roles=body?.roles;
        error.mfaRequired=body?.mfaRequired===true;
        throw error;
    }
    return body;
}
const call=(operation,data)=>api('/workspace/'+operation,data);
const serverGame=id=>state.view.servers.find(server=>server.id===id)?.game_kind;

async function refreshSiteProfile(){
    siteProfile=await call('site-profile');
    for(const span of document.querySelectorAll('[data-site-name]'))span.textContent=siteProfile.siteName;
    document.title=siteProfile.siteName+' · 管理平台';
    set('siteDescription',siteProfile.siteDescription);
    window.StationAppeal?.setProfile(siteProfile);
    set('siteAnnouncement',siteProfile.loginAnnouncement);
    set('siteMaintenance',siteProfile.maintenance?siteProfile.maintenanceMessage:'');
    const links=[];
    for(const [title,target] of [['社区规则',siteProfile.rulesUrl],['隐私说明',siteProfile.privacyUrl],
        ['联系站点',siteProfile.supportEmail?'mailto:'+siteProfile.supportEmail:'']]){
        if(!target)continue;
        const link=document.createElement('a');
        link.textContent=title;
        link.href=target;
        links.push(link);
    }
    el('siteLinks').replaceChildren(...links);
}

el('capRetry').onclick=async()=>{
    const button=el('capRetry');
    button.disabled=true;
    try{
        await refreshSiteProfile();
        mountCaptcha();
        el('capMount').scrollIntoView({block:'nearest'});
    }catch{set('capHint','验证服务暂不可用，请稍后重试。');}
    finally{button.disabled=false;}
};
function mountCaptcha(){
    capToken=null;
    const config=siteProfile.captcha||{};
    const needed=state.signup?config.sendCode||config.signup:config.login;
    el('capPanel').hidden=!needed;
    el('capMount').replaceChildren();
    set('capHint','');
    if(!needed)return;
    if(!config.ready||!customElements.get('cap-widget')){
        set('capHint','人机验证暂不可用，请刷新页面后重试。');
        return;
    }
    if(window.StationLocal && ![location.origin,'https://cap.example.org'].includes(new URL(config.endpoint,location.href).origin)){
        set('capHint','当前客户端不支持该站点的验证地址。请暂用浏览器登录，并联系管理员更新客户端。');
        return;
    }
    const widget=document.createElement('cap-widget');
    widget.setAttribute('data-cap-api-endpoint',config.endpoint);
    widget.setAttribute('data-cap-lang','zh');
    widget.setAttribute('data-cap-i18n-initial-state','确认您是真人');
    widget.setAttribute('data-cap-i18n-verifying-label','正在验证');
    widget.setAttribute('data-cap-i18n-solved-label','已通过人机验证');
    widget.setAttribute('data-cap-i18n-error-label','验证失败，点击重试');
    widget.setAttribute('data-cap-i18n-csp-error-label','页面阻止了验证组件');
    widget.addEventListener('solve',event=>{
        if(widget.isConnected){capToken=event.detail?.token||null;set('capHint','');}
    });
    widget.addEventListener('reset',()=>{if(widget.isConnected)capToken=null;});
    widget.addEventListener('error',event=>{
        if(!widget.isConnected)return;
        capToken=null;
        if(event.detail?.code==='instr_csp_blocked'){
            set('capHint',window.StationLocal
                ?'客户端阻止了验证组件。请点下方“检查客户端更新”，或暂用系统浏览器登录。'
                :'页面阻止了验证组件。请刷新页面，若仍失败请联系站点管理员。');
            return;
        }
        if(event.detail?.code==='instr_timeout'){
            set('capHint','验证超时。请重新加载验证，并在验证完成前保持本页面打开。');
            return;
        }
        set('capHint','验证未完成。请点“重新加载验证”后再次勾选，已填写的内容会保留。');
    });
    el('capMount').append(widget);
}

async function authRequest(route,body){
    const required=siteProfile.captcha?.[{'send-code':'sendCode',signup:'signup'}[route]||'login'];
    if(!required)return call(route,body);
    if(!siteProfile.captcha.ready||!customElements.get('cap-widget'))throw Error('人机验证暂不可用，请稍后重试');
    if(!capToken)throw Error('请先勾选人机验证');
    const token=capToken;
    capToken=null;
    try{return await call(route,{...body,capToken:token});}
    finally{if(!el('signIn').hidden)mountCaptcha();}
}

function action(id,handler,form=false) {
    el(id).addEventListener(form?'submit':'click',async event=>{
        event.preventDefault();
        const button=form?event.submitter:event.currentTarget;
        if(button?.disabled)return;
        if(button)button.disabled=true;
        StationFeedback.remember(button);
        const notice=el('console').hidden?'authStatus':'status';
        set(notice,'');
        try { await handler(); }
        catch(error) { set(el('accountDrawer').open?'drawerMessage':notice,error.message); }
        finally { if(button)button.disabled=false; }
    });
}
function startAuth(role) {
    state.role=Object.hasOwn(loginNames,role)?role:'owner';
    el('signIn').hidden=false;
    el('console').hidden=true;
    el('accountForm').hidden=false;
    recoveryToken=null;
    el('roleAlternatives').hidden=true;
    el('roleAlternatives').replaceChildren();
    for(const id of Object.keys(loginNames))el(id+'Entry').toggleAttribute('aria-current',state.role===id);
    setSignup(false);
}
function setSignup(enabled,recovering=false) {
    state.signup=enabled;
    state.recovering=recovering;
    state.challenge=null;
    el('mfaLoginField').hidden=true;
    el('loginOtp').required=false;
    el('loginOtp').value='';
    el('optionalEntry').hidden=recovering||state.role!=='member';
    el('switchAccount').hidden=recovering||state.role==='platform'||siteProfile.maintenance||
        (state.role==='member'?!siteProfile.memberRegistration:!siteProfile.ownerRegistration);
    el('recoveryCodePanel').hidden=!recovering||!!recoveryToken;
    el('recoveryCode').required=recovering&&!recoveryToken;
    el('recoveryCode').value='';
    el('signupName').hidden=el('signupCode').hidden=!enabled;
    el('name').required=el('emailCode').required=enabled;
    const newPassword=enabled||recovering;
    el('password').type='password';
    el('togglePassword').setAttribute('aria-pressed','false');
    set('togglePassword','显示');
    el('password').autocomplete=newPassword?'new-password':'current-password';
    el('password').minLength=newPassword?siteProfile.passwordMinimum:0;
    el('passwordHint').hidden=!newPassword;
    set('passwordLabel',newPassword?'新密码':'密码');
    set('entryName',recovering?(recoveryToken?'为当前管理账号设置新密码。':'使用管理账号绑定的邮箱接收重设验证码。'):
        {owner:'用服主邮箱登录，进入本服的管理空间。',platform:'使用中心平台管理员邮箱登录。',member:'使用已加入服主权限组的邮箱。可用邀请码快速定位。'}[state.role]);
    set('passwordHint','至少 '+siteProfile.passwordMinimum+' 个字符');
    set('authHeading',recovering?'找回密码':enabled?'验证邮箱并注册':loginNames[state.role]+'登录');
    set('submitAccount',recovering?'重设密码':enabled?'验证并注册':'登录');
    set('switchAccount',enabled?'已有账号，返回登录':'注册账号');
    set('forgotPassword',recovering?'返回登录':'忘记密码');
    mountCaptcha();
}
for(const role of Object.keys(loginNames))action(role+'Entry',()=>{startAuth(role);el('email').focus();});
const loginContext=()=>({role:state.role,entry:state.role==='member'?value('entryCode'):''});
action('switchAccount',()=>setSignup(!state.signup));
action('togglePassword',()=>{
    const visible=el('password').type==='password';
    el('password').type=visible?'text':'password';
    el('togglePassword').setAttribute('aria-pressed',String(visible));
    set('togglePassword',visible?'隐藏':'显示');
});
action('forgotPassword',()=>{
    el('password').value='';
    if(state.recovering)startAuth(state.role);
    else setSignup(false,true);
});
action('sendRecovery',async()=>{
    if(!el('email').reportValidity())return;
    const result=await authRequest('recovery/send',{email:value('email')});
    set('authStatus','如果这个邮箱有启用的账号，将收到重设验证码，有效期 '+result.expiresMinutes+' 分钟。'+
        (siteProfile.captcha.login?'提交新密码前请再次完成人机验证。':''));
});
action('sendCode',async()=>{
    if(!el('email').reportValidity())return;
    const email=value('email');
    const data=await authRequest('send-code',{email,...loginContext()});
    state.challenge={id:data.challenge,email};
    set('authStatus','验证码已发送，'+data.expiresMinutes+' 分钟内有效。'+
        (siteProfile.captcha?.signup?'完成注册前请再次勾选人机验证。':''));
});
action('accountForm',async()=>{
    const email=value('email');
    const data={email,...loginContext(),remember:el('rememberDevice').checked,password:el('password').value};
    el('roleAlternatives').hidden=true;
    if(state.recovering){
        await authRequest('recovery/reset',{email,password:data.password,token:recoveryToken||value('recoveryCode')});
        el('password').value='';
        startAuth(state.role);
        set('authStatus','密码已重设，请使用新密码登录。');
        return;
    }
    if(state.signup){
        if(state.challenge?.email!==email)throw Error('请先给当前邮箱发送验证码');
        await authRequest('signup',{...data,name:value('name'),code:value('emailCode'),challenge:state.challenge.id});
    }else {
        try{await authRequest(window.StationLocal?'client-login':'login',{...data,otp:value('loginOtp')});}
        catch(error){
            if(error.mfaRequired){
                el('mfaLoginField').hidden=false;
                el('loginOtp').required=true;
                el('loginOtp').value='';
                el('loginOtp').focus();
                if(siteProfile.captcha.login)error.message+='，并重新通过人机验证。';
            }
            const roles=Array.isArray(error.roles)?error.roles.filter(role=>Object.hasOwn(loginNames,role)):[];
            if(roles.length){
                el('roleAlternatives').replaceChildren(...roles.map(role=>{
                    const button=textNode('button','切换到'+loginNames[role]);
                    button.onclick=()=>{startAuth(role);set('authStatus',siteProfile.captcha.login?'已切换。请重新完成人机验证后登录。':'已切换，请登录。');};
                    return button;
                }));
                el('roleAlternatives').hidden=false;
            }
            throw error;
        }
    }
    el('accountForm').reset();
    const currentUrl=new URL(location.href);
    currentUrl.searchParams.delete('owner');
    currentUrl.searchParams.delete('aux');
    currentUrl.searchParams.set('login',state.role);
    history.replaceState(null,'',currentUrl);
    await reload();
    await loadScreen();
},true);
action('logout',async()=>{
    await call('logout',{});
    const next=new URL(location.href);
    next.searchParams.delete('page');
    next.hash='';
    location.replace(next);
});
action('refresh',async()=>{
    if(state.active==='siteSettings'&&!await allowSettingsLeave())return;
    await reload();await loadScreen();
});
el('securityShortcut').onclick=()=>openScreen('sessions',true);

function options(id,entries) {
    const current=value(id);
    el(id).replaceChildren(...entries.map(([key,label])=>new Option(label,key,false,key===current)));
}
function textNode(tag,text,className) {
    const node=document.createElement(tag);
    if(className)node.className=className;
    node.textContent=text;
    return node;
}
function tableAt(id,headers,rows,empty) {
    if(!rows.length){el(id).replaceChildren(textNode('p',empty));return;}
    const table=document.createElement('table');
    table.className='table';
    const header=table.createTHead().insertRow();
    for(const label of headers)header.append(textNode('th',label));
    const body=table.createTBody();
    for(const row of rows){
        const tr=body.insertRow();
        row.forEach((items,index)=>{
            const td=tr.insertCell();
            td.dataset.label=headers[index];
            td.append(...[items].flat());
        });
    }
    el(id).replaceChildren(table);
}
function metrics(id,entries) {
    el(id).replaceChildren(...entries.map(([label,count])=>{
        const block=document.createElement('div');
        block.append(textNode('span',label),textNode('strong',count));
        return block;
    }));
}
function serverTable(id,servers,inspect) {
    tableAt(id,['逻辑服','主机','游戏','节点连接','插件',...(inspect?['查看']:[])],servers.map(server=>[
        [textNode('strong',server.name),textNode('small',server.id)],
        server.host_name||'未分配',
        server.game_kind==='classified'?'Classified Site':'Secret Laboratory',
        textNode('span',server.online?'在线':server.last_poll?'离线':'待接入',server.online?'tag online':'tag'),
        [server.plugin_version||'—',...(state.view.workspace?.owns&&server.game_kind==='classified'?
            [Object.assign(document.createElement('div'),{id:'offer-'+server.id})]:[]),...(state.view.workspace?.owns&&server.game_kind==='classified'?
            [textNode('small',server.migration_ready?'迁移扫描已连接':'等待迁移扫描')]:[]),...(server.game_kind==='classified'&&server.online&&server.plugin_online?
            [textNode('small',roundLabel(server.round_state))]:[])],...(inspect?[[operationButton('连接详情',()=>inspect(server.id)),
            ...(state.view.workspace?.owns?[operationButton('下载插件和守护程序',()=>openNodePackage(server.id)),
                ...(server.game_kind==='classified'?[operationButton('老服迁移',()=>openNativeMigration(server.id))]:[])]:[])]]:[])
    ]),'还没有可查看的逻辑服。');
}
async function reload() {
    const model=await call('admin/overview');
    if(el('onlineArchive').open)el('onlineArchive').close();
    if(state.view?.workspace?.id!==model.workspace?.id){
        selectedInstance=null;
        el('connectionFilter').value=el('serverSearch').value='';
        showTeamTab('members');
        clearNode();
        closeAccountControl();
        if(!el('nativeMigration').hidden)closeNativeMigration();
        live.players=[];
        live.locations=[];
        cancelOnline();
        el('onlineRows').replaceChildren();
        el('onlineCommands').replaceChildren();
        set('onlineState','');
    }
    state.view=model;
    const space=model.workspace;
    const owns=space?.owns;
    el('console').hidden=false;
    el('signIn').hidden=true;
    set('accountName',model.name);
    set('contextName',space?.name || (model.platform?'站点中心':model.name));
    set('contextRole',model.reviewer&&!model.platform?'站点审核员':model.role==='platform'&&!model.platform?'服务器运维':loginNames[model.role]);

    el('goEnroll').hidden=!owns;
    el('createSpace').hidden=!!space||model.role!=='owner';
    el('entryPanel').hidden=el('fleetLink').hidden=!owns;
    el('enroll').hidden=!owns||model.servers.length>0;
    el('contextSelector').hidden=model.role!=='member'||!!space&&model.choices.length<2;
    options('contextChoice',[['','选择授权范围'],...model.choices.map(row=>[row.id,row.name])]);
    el('contextChoice').value=space?.id||'';
    if(owns){
        el('shareCode').value=space.code;
        el('shareLink').value=new URL('/workspace.html?login=member&owner='+encodeURIComponent(space.code),location.origin).href;
    }
    metrics('summary',[['逻辑服',model.servers.length],['在线节点',model.servers.filter(server=>server.online).length],
        [owns?'成员':'组内权限',owns?model.members.length:model.granted.length]]);
    renderServerDirectory();
    options('group',[['','新建权限组'],...model.groups.map(group=>[group.id,group.name])]);
    options('memberGroup',model.groups.map(group=>[group.id,group.name]));
    el('memberSave').disabled=!model.groups.length;
    set('memberInviteHelp',model.workspace?.owns&&!model.groups.length?'请先建立一个权限组，再邀请管理成员。':'');
    options('toolServer',model.servers.map(server=>[server.id,server.name+(server.plugin_online?'':' · 离线')]));
    if(!value('toolServer')&&model.servers.length)el('toolServer').value=model.servers[0].id;
    options('operationServer',model.servers.map(server=>[server.id,server.name]));
    const toolKinds=[];
    if(has('penalty.read','warning.issue','ban.issue'))toolKinds.push('penalties');
    if(has('warning.read'))toolKinds.push('warnings');
    const onlineEnabled=has('live.read')&&model.servers.length>0;
    const titleServers=owns?model.servers.filter(server=>server.game_kind==='classified'):[];
    preferAvailable(model.servers);
    options('titleListServer',titleServers.map(server=>[server.id,server.name]));
    options('headServer',titleServers.map(server=>[server.id,server.name]));
    options('toolKind',toolKinds.map(key=>[key,actions[key][0]]));
    loadGroup();
    memberTable();
    const items=StationPortal.draw(el('nav'),model,openScreen);
    showScreen(items.includes(state.active)?state.active:'home');
}
function canOpen(id){return Object.hasOwn(screens,id)&&!!el('nav').querySelector(`[data-page="${id}"]`);}
async function openScreen(id,focus=false){
    if(!canOpen(id)||state.active==='siteSettings'&&!await allowSettingsLeave())return;
    if(id!==state.active){
        const url=new URL(location.href);
        url.searchParams.delete('server');
        if(id==='home')url.searchParams.delete('page');else url.searchParams.set('page',id);
        history.pushState(null,'',url);
    }
    showScreen(id);
    setMobileMenu(false);
    if(focus){window.scrollTo(0,0);el('title').focus({preventScroll:true});}
    loadScreen().catch(error=>set('status',error.message));
}
window.addEventListener('popstate',async()=>{
    if(el('console').hidden)return;
    if(state.active==='siteSettings'&&!await allowSettingsLeave()){
        const restored=new URL(location.href);restored.searchParams.set('page','siteSettings');
        history.pushState(null,'',restored);return;
    }
    const id=new URL(location.href).searchParams.get('page')||'home';
    showScreen(canOpen(id)?id:'home');
    setMobileMenu(false);
    loadScreen().catch(error=>set('status',error.message));
});
function setMobileMenu(open){
    el('mobileMenu').setAttribute('aria-expanded',String(open));
    el('console').classList.toggle('menu-open',open);
}
document.addEventListener('pointerdown',event=>{if(!event.target.closest('.side'))setMobileMenu(false);});
el('mobileMenu').onclick=()=>setMobileMenu(el('mobileMenu').getAttribute('aria-expanded')!=='true');
el('console').addEventListener('keydown',event=>{
    if(event.key==='Escape'&&el('console').classList.contains('menu-open')){
        setMobileMenu(false);el('mobileMenu').focus();
    }
});
el('contextChoice').addEventListener('change',async()=>{
    const context=value('contextChoice');
    if(!context)return;
    try{await call('admin/context',{context});await reload();await loadScreen();}
    catch(error){set('status',error.message);}
});
function showScreen(id){
    if(state.active==='developer'&&id!=='developer')StationDeveloper.close();
    if(state.active==='market'&&id!=='market')StationMarket.close();
    if(id!=='botKeys')clearBotKey();
    if(id!=='servers'&&!el('nativeMigration').hidden)closeNativeMigration();
    if(state.active==='servers' && id!=='servers'){clearNode();el('enroll').hidden=true;}
    if(state.active==='review'&&id!=='review'){++proposalQueryVersion;resetProposal();}
    if(state.active==='online' && id!=='online'){cancelOnline();live.pinned=null;}
    if(id==='online'&&state.active!=='online')preferAvailable(state.view.servers);
    if(state.active==='online' && id!=='online' && el('onlinePenalty').open)el('onlinePenalty').close();
    if(state.active!==id)document.querySelectorAll('.ban-dialog[open]').forEach(d=>d.close());
    if(state.active!==id&&el('onlineArchive').open)el('onlineArchive').close();
    if(id!=='titleList'&&state.active==='titleList'){
        titleListState.run++;
        if(el('quickTitle').open)el('quickTitle').close();
    }
    if(state.active==='accounts' && id!=='accounts')closeAccountControl();
    if(state.active==='team'&&id!=='team'){selectedMember=null;el('memberDetails').hidden=true;}
    state.active=id;
    set('currentSection',screens[id][0]);
    StationPortal.markCurrent(id);
    document.title=screens[id][0]+' · '+el('contextName').textContent;
    set('status','');
    [el('title').textContent,el('subtitle').textContent]=screens[id];
    for(const key of Object.keys(screens))el(key).hidden=key!==id;
    for(const button of el('nav').querySelectorAll('[data-page]')){
        if(button.dataset.page===id)button.setAttribute('aria-current','page');else button.removeAttribute('aria-current');
    }
    const url=new URL(location.href);
    if(id==='home')url.searchParams.delete('page');else url.searchParams.set('page',id);
    if(url.href!==location.href)history.replaceState(null,'',url);
}
async function loadScreen(){
    if(state.active==='branches')await loadBranches();
    if(state.active==='servers'){
        const requested=new URL(location.href).searchParams.get('server');
        if(requested&&state.view.servers.some(row=>row.id===requested)){
            el('connectionFilter').value=el('serverSearch').value='';
            renderServerDirectory();
            selectedInstance=requested;
            renderInstanceStatus(true);
            if(new URL(location.href).searchParams.get('focus')==='credential'&&!el('rotateCredential').hidden){
                el('rotateCredential').focus();el('rotateCredential').scrollIntoView({block:'center'});
            }
        }
        await checkOwnerUpdates();
    }
    if(['bans','staffRank','botKeys'].includes(state.active))await loadCommunity(state.active);
    if(state.active==='home')await loadHome();
    if(state.active==='developer')await StationDeveloper.open();
    if(state.active==='market')await StationMarket.open();
    if(state.active==='online')await refreshOnline();
    if(state.active==='titleList')await loadTitleList();
    if(state.active==='titles')await loadHeads();
    if(state.active==='tools')await loadTool();
    if(state.active==='review')await loadProposals();
    if(state.active==='appeals')await loadAppeals();
    if(state.active==='accounts')await loadAccounts(accountList.page);
    if(state.active==='siteSettings')await loadSiteSettings();
    if(state.active==='platform')await loadPlatform();
    if(state.active==='workspaces')await loadWorkspaces();
    if(state.active==='alerts')await loadAlerts();
    if(state.active==='siteAudit')await openAudit();
    if(state.active==='operations')await openOperations();
    if(state.active==='sessions')await loadSessions();
    if(state.active==='playerHistory')await openPlayerDirectory();
    if(state.active==='gameLogs'){
        el('fromGameLogToAudit').hidden=!canOpen('siteAudit');
        await loadGameLogs();
    }
    if(state.active==='banGroups')await loadBanGroups();
}

