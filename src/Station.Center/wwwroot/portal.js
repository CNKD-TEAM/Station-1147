// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
window.StationPortal=(()=>{
const screens = {
    home:['工作台','处理当前身份可访问的管理任务。'],
    servers:['游戏服','查看授权范围内的游戏服与节点连接。'],
    developer:['开发者中心','管理插件版本、审核进度和购买授权。'],
    market:['插件市场','管理游戏服扩展、客户端界面和管理组权限。'],
    online:['在线玩家','查看本服在线名单、当前位置和操作回执。'],
    titleList:['称号管理','查看玩家的称号、来源和同步状态。可单独修改显示，保留原有权限。'],
    titles:['身份与权限','配置玩家与身份组，管理称号样式和游戏权限。'],
    team:['成员与权限组','给成员分配可管理的逻辑服和组内权限。'],
    tools:['治理与日志','选择逻辑服和已授权的管理工具。'],
    operations:['逻辑服管理','警告规则、理由模板、合作关系和节点运维。'],
    bans:['封禁管理','按分服组或逻辑服查看处罚，提交全局封禁与申诉。'],
    branches:['分服同步组','同一社区的多个逻辑服共享管理设置。每个服只能加入一个分服组。'],
    staffRank:['管理在线时长','按游戏 UID 统计管理成员在本服的在线时间。'],
    botKeys:['群助手','复制 API 地址，管理服主的只读 Key。'],
    playerHistory:['玩家档案','查找有警告或封禁记录的玩家，离线时也可查看档案。'],
    gameLogs:['游戏日志','查看授权逻辑服的击杀、玩家进出与关键游戏状态。'],
    banGroups:['服务器组封禁','管理本服主范围内的组封禁与成员服。'],
    sessions:['账号安全','查看和撤销自己的登录会话。'],
    platform:['平台总览','查看全站逻辑服、节点回执与待处理任务。'],
    workspaces:['服主空间','查看各服主的账号状态、成员数量和纳管逻辑服。'],
    alerts:['运维告警','查看授权范围内的告警与确认记录。'],
    siteAudit:['审查审计','按操作人、逻辑服、事件和时间检索审计记录。'],
    accounts:['账号管理','查询全站管理账号，调整角色、登录状态和在线会话。'],
    siteSettings:['站点管理','配置站点资料、账号策略、邮件验证、全局治理和维护。'],
    review:['全局封禁审核','在中心查看提案、证据与审理状态。'],
    appeals:['申诉工单','查看并处理中心权限范围内的申诉。']
};

const groups=[
    ['总览',['home','platform','alerts']],
    ['服务器',['fleet','processDesk','fileDesk','servers','market','developer','operations','branches','titleList','titles','gameLogs']],
    ['玩家',['live','directory','online','tools','playerHistory']],
    ['封禁与申诉',['bans','review','appeals','banGroups']],
    ['平台管理',['workspaces','accounts','siteSettings']],
    ['人员与安全',['team','staffRank','botKeys','trace','siteAudit','sessions']]
];
const labels={fileDesk:'文件管理',processDesk:'进程管理',fleet:'服务器控制',servers:'接入与下载',live:'实时玩家',directory:'玩家目录',online:'游戏指令',tools:'警告与处罚',playerHistory:'处罚档案',operations:'规则与运维',trace:'审计追踪',siteAudit:'操作记录'};
const paths={
    branches:'M3 3h7v5H3z M14 16h7v5h-7z M3 16h7v5H3z M6 8v8m0-4h11v4',
    staffRank:'M3 20h18 M6 17v-6 M12 17V4 M18 17V8',
    bans:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0 M6 6l12 12',
    botKeys:'M4 4h16v13H9l-5 4z M8 9h8m-8 4h5',
    home:'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
    platform:'M3 20h18 M5 16V9 M12 16V4 M19 16v-5',
    alerts:'M5 17h14l-2-4V9a5 5 0 0 0-10 0v4z M10 20h4',
    fileDesk:'M3 5h7l2 3h9v12H3z',processDesk:'M2 12h5l3-8 4 16 3-8h5',
    fleet:'M3 4h18v6H3z M3 14h18v6H3z M6 7h1 M6 17h1',
    servers:'M12 3v12m-5-5 5 5 5-5 M4 15v5h16v-5',
    operations:'M3 7h5m4 0h9 M8 5h4v4H8z M3 17h10m4 0h4 M13 15h4v4h-4z',
    titleList:'M4 5h2 M10 5h10 M4 12h2 M10 12h10 M4 19h2 M10 19h10',
    titles:'M3 6l5 5 4-7 4 7 5-5-2 11H5z M6 20h12',
    gameLogs:'M5 3h14v18H5z M8 8h8m-8 4h8m-8 4h5',
    live:'M2 12h5l3-8 4 16 3-8h5',
    directory:'M4 4h16v16H4z M9 9a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M7 17q5-7 10 0',
    developer:'M8 6l-6 6 6 6m8-12 6 6-6 6M14 3l-4 18',
    market:'M4 4h6v6H4z M14 4h6v6h-6z M4 14h6v6H4z M17 14v6 M14 17h6',
    online:'M3 4h18v16H3z M7 9l3 3-3 3m6 0h4',
    tools:'M12 2l9 17H3z M12 9v4m0 3v.1',
    playerHistory:'M3 6h7l2 2h9v12H3z M8 12h8m-8 4h5',
    banGroups:'M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0 M6 6l12 12',
    review:'M12 2l8 3v7q0 6-8 10-8-4-8-10V5z M8 12l3 3 5-6',
    appeals:'M3 4h18v13H9l-6 4z M7 9h10m-10 4h6',
    workspaces:'M4 21V3h11v18 M15 9h5v12H3 M8 8h3m-3 5h3',
    accounts:'M8 8a4 4 0 1 0 8 0a4 4 0 1 0-8 0 M4 21q0-6 8-6t8 6',
    siteSettings:'M12 2l9 5v10l-9 5-9-5V7z M9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0',
    team:'M5 8a4 4 0 1 0 8 0a4 4 0 1 0-8 0 M2 20q0-5 7-5t7 5 M16 5q6 3 0 7m2 3q4 1 4 5',
    trace:'M3 11a8 8 0 1 0 16 0a8 8 0 1 0-16 0 M17 17l5 5m-14-11 2 2 4-4',
    siteAudit:'M4 9a9 9 0 1 1 0 6 M4 4v5h5m3-2v6l3 2',
    sessions:'M5 10h14v11H5z M8 10V7a4 4 0 1 1 8 0v3m-4 4v3'
};
function icon(id){
    const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
    svg.setAttribute('viewBox','0 0 24 24');
    svg.setAttribute('aria-hidden','true');
    const path=document.createElementNS(svg.namespaceURI,'path');
    path.setAttribute('d',paths[id]);
    svg.append(path);
    return svg;
}
function available(model){
    const space=model.workspace, owns=space?.owns;
    const has=(...keys)=>keys.some(key=>model.granted.includes(key));
    const onlineEnabled=has('live.read')&&model.servers.length>0;
    const titleServers=owns?model.servers.filter(server=>server.game_kind==='classified'):[];
    const canGovern=has('penalty.read','warning.issue','ban.issue','warning.read');
    const items=['home',...(model.platform||model.role==='owner'?['developer']:[]),...(model.platform||owns||model.servers.length&&has('penalty.read','appeal.submit')?['bans']:[]),
        ...(owns&&model.role==='owner'?['botKeys']:[]),...(model.platform||titleServers.length?['staffRank']:model.role==='member'&&model.servers.some(s=>s.game_kind==='classified')?['staffRank']:[]),...(space?['servers']:[]),...(space&&model.servers.some(s=>s.game_kind==='classified')?['market']:[]),...(onlineEnabled?['online']:[]),...(owns?['team','branches']:[]),...(titleServers.length?['titleList','titles']:[]),...(canGovern&&model.servers.length?['tools']:[]),
        ...(model.servers.length&&(owns||has('rule.read','rule.edit','template.edit','proposal.read','proposal.submit','audit.read'))?['operations']:[]),
        ...(model.platform||model.reviewer||model.servers.length&&has('penalty.read')?['playerHistory']:[]),
        ...(owns&&model.servers.length?['banGroups']:[]),
        ...(model.platform?['platform','workspaces','accounts','siteSettings']:[]),
        ...(model.platform||owns||model.servers.length&&has('audit.read')?['alerts']:[]),
        ...(model.platform||model.reviewer||owns||model.servers.length&&has('audit.read')?['siteAudit']:[]),
        ...(model.platform||model.reviewer||model.servers.some(server=>server.game_kind==='classified')&&has('audit.read')?['gameLogs']:[]),
        ...(model.platform||model.reviewer?['review']:[]),...(model.reviewer?['appeals']:[]),'sessions'];

    if(['platform','owner'].includes(model.role))items.push('fleet');
    if(model.platform||owns)items.push('processDesk','fileDesk');
    if(onlineEnabled&&!model.platform){
        items.push('live');
        if(has('penalty.read'))items.push('directory');
    }
    if(items.includes('siteAudit'))items.push('trace');
    return items;
}
// A packaged document has no HTTP directory index. Keep hash changes on the same player page.
const playerPage=/^\/v2(?:\/(?:index\.html)?)?$/.test(location.pathname)?'':'/v2/index.html';
const urls={fileDesk:'/v2/fleet.html?area=files',processDesk:'/v2/fleet.html?area=process',fleet:'/v2/fleet.html',
    live:playerPage+'#/live',directory:playerPage+'#/players',trace:'/v2/audit.html'};
function draw(nav,model,open){
    const items=available(model);
    const list=[];
    const input=document.createElement('input');
    input.type='search';
    input.placeholder='搜索菜单';
    input.setAttribute('aria-label','搜索菜单');
    input.className='menu-search';
    for(const [title,ids] of groups){
        const group=document.createElement('div');
        group.className='nav-group';
        const label=document.createElement('small');
        label.className='nav-label';
        label.textContent=title;
        group.append(label);
        for(const id of ids.filter(key=>items.includes(key))){
            const local=open&&!urls[id];
            const link=document.createElement(local?'button':'a');
            if(local){
                link.type='button';
                link.dataset.page=id;
                link.onclick=()=>{open(id,true);input.value='';filter();};
            }else{
                link.href=urls[id]||'/workspace.html?login='+model.role+'&page='+id;
                if(id==='fleet')link.id='openFleet';
                link.dataset.route=id;
            }
            link.textContent=labels[id]||screens[id][0];
            link.prepend(icon(id));
            link.dataset.keywords=link.textContent+(id==='titleList'?' 头衔列表 称号列表 原生头衔 个性称号':id==='titles'?' 身份头衔 头衔编辑 称号管理':'')+' '+(screens[id]?.join(' ')||'')+(id==='bans'?' 申诉 工单 代申诉 提交全局封禁 解封 误判':'')+(id==='fleet'?' 启动 暂停 重启 回收站 强制更新':id==='servers'?' 安装包 插件 守护程序':'');
            group.append(link);
        }
        if(group.childElementCount>1)list.push(group);
    }
    const empty=document.createElement('small');
    empty.hidden=true;
    empty.textContent='没有匹配的菜单';
    function filter(){
        for(const group of list){
            for(const link of group.querySelectorAll('[data-keywords]'))link.hidden=!link.dataset.keywords.toLowerCase().includes(input.value.trim().toLowerCase());
            group.hidden=!group.querySelector('[data-keywords]:not([hidden])');
        }
        empty.hidden=list.some(g=>!g.hidden);
    }
    input.oninput=filter;
    input.onkeydown=e=>{
        if(e.key==='Escape'){input.value='';filter();}
        if(e.key==='Enter')nav.querySelector('[data-keywords]:not([hidden])')?.click();
    };
    nav.replaceChildren(input,...list,empty);
    mountTools(nav,model);
    return items;
}
document.addEventListener('keydown',e=>{
    if((e.ctrlKey||e.metaKey)&&e.key.toLowerCase()==='k'){
        if(finder&&!document.querySelector('dialog[open]')&&!document.getElementById('console')?.hidden){
            e.preventDefault();finder();
        }
    }
});
let finder;
function markCurrent(id){
    for(const link of document.querySelectorAll('.quick-dock [data-destination]')){
        if(link.dataset.destination===id)link.setAttribute('aria-current','page');
        else link.removeAttribute('aria-current');
    }
}
function mountTools(nav,model){
    const root=document.getElementById('console')||document.body;
    root.querySelectorAll('.quick-dock,.finder,.nav-tools').forEach(item=>item.remove());
    const modal=document.createElement('dialog');
    modal.className='finder';
    modal.setAttribute('aria-label','查找功能或逻辑服');
    modal.innerHTML='<div class="find-line"><input type="search" autocomplete="off" aria-label="查找功能或逻辑服" placeholder="查找功能、服名或 ServerId"><button type="button">关闭</button></div><div class="find-results"></div>';
    const input=modal.querySelector('input'),results=modal.querySelector('.find-results');
    modal.querySelector('button').onclick=()=>modal.close();
    const destinations=new Map([...nav.querySelectorAll('[data-keywords]')].map(item=>[item.dataset.page||item.dataset.route,item]));
    const entries=[...destinations].map(([id,link])=>({id,title:link.textContent,keywords:link.dataset.keywords,run:()=>link.click()}));
    if(destinations.has('servers'))for(const s of model.servers){
        const url=new URL('/workspace.html',location.origin);
        url.searchParams.set('login',model.role);
        url.searchParams.set('page','servers');url.searchParams.set('server',s.id);
        entries.push({id:'fleet',title:s.name,keywords:[s.name,s.id,s.host_name].join(' '),detail:s.id,run:()=>location.assign(url)});
    }
    const render=()=>{
        const q=input.value.toLowerCase().trim();
        const matches=entries.filter(e=>e.keywords.toLowerCase().includes(q)).slice(0,50);
        results.replaceChildren(...matches.map(entry=>{
            const button=document.createElement('button');
            button.type='button';
            const label=document.createElement('span');
            label.textContent=entry.title;
            if(entry.detail){
                const hint=document.createElement('small');hint.textContent=entry.detail;label.append(hint);
            }
            button.append(icon(entry.id),label);
            button.onclick=()=>{modal.close();entry.run();};
            return button;
        }));
        if(!matches.length)results.textContent='没有匹配项，请检查名称或当前授权范围。';
    };
    input.oninput=render;
    modal.onkeydown=event=>{
        const controls=[input,...results.children],i=controls.indexOf(document.activeElement);
        if(event.key==='Enter'&&i===0){event.preventDefault();results.firstChild?.click?.();}
        if(event.key==='ArrowDown'||event.key==='ArrowUp'){
            event.preventDefault();controls[(i+(event.key==='ArrowDown'?1:-1)+controls.length)%controls.length].focus();
        }
    };
    finder=()=>{input.value='';render();modal.showModal();input.focus();results.scrollTop=0;};
    const openButton=document.getElementById('openFinder');
    if(openButton)openButton.onclick=finder;
    const controls=document.createElement('div');
    controls.className='nav-tools';
    const switcher=document.createElement('button');
    switcher.type='button';
    const syncTheme=()=>{switcher.textContent=document.documentElement.dataset.theme==='night'?'浅色模式':'深色模式';};
    let switching=false;
    switcher.onclick=async()=>{
        if(switching)return;
        const root=document.documentElement;
        const theme=root.dataset.theme==='night'?'day':'night';
        const apply=()=>{
            root.dataset.theme=theme;window.stationAppearance?.(theme);
            syncTheme();
            try{localStorage.setItem('station.appearance',theme);}catch{}
        };
        if(!document.startViewTransition||matchMedia('(prefers-reduced-motion: reduce)').matches){
            apply();return;
        }
        switching=true;
        root.classList.add('theme-reveal');
        try{
            const transition=document.startViewTransition(apply);
            transition.ready.catch(()=>{}); // The browser can skip capture when backgrounded.
            await transition.finished;
        }catch{apply();}
        finally{root.classList.remove('theme-reveal');switching=false;}
    };
    syncTheme();
    window.addEventListener('station-theme',syncTheme);
    controls.append(switcher);
    const find=document.createElement('button');
    find.type='button';find.title='Ctrl + K';find.textContent='快速查找';find.onclick=finder;controls.append(find);
    nav.after(controls);
    const dock=document.createElement('div');
    dock.className='quick-dock';
    const links=model.platform?['home','fleet','bans','appeals','accounts','alerts']:['home','live','bans','fleet','tools','servers','sessions'];
    for(const id of links.filter(id=>destinations.has(id)).slice(0,4)){
        const btn=document.createElement('button');
        btn.type='button';btn.dataset.destination=id;
        btn.append(icon(id),({bans:'封禁',appeals:'申诉',home:'工作台',live:'玩家',fleet:'控制台',tools:'处罚',alerts:'告警',accounts:'账号',servers:'游戏服',sessions:'安全'})[id]);
        btn.setAttribute('aria-label',btn.textContent.trim());
        btn.onclick=()=>destinations.get(id).click();
        dock.append(btn);
    }
    dock.append(find.cloneNode(true));dock.lastChild.textContent='查找';dock.lastChild.setAttribute('aria-label','查找');dock.lastChild.prepend(icon('trace'));dock.lastChild.onclick=finder;
    for(const btn of dock.children){
        const text=btn.lastChild;
        if(text?.nodeType===Node.TEXT_NODE){
            const caption=document.createElement('span');caption.textContent=text.textContent;text.replaceWith(caption);
        }
        btn.title=btn.getAttribute('aria-label');
    }
    dock.setAttribute('role','navigation');
    dock.setAttribute('aria-label','常用功能');
    const menu=nav.parentElement.querySelector('[aria-controls="'+nav.id+'"]');
    if(menu){
        menu.textContent='全部功能';
        if(!menu.querySelector('svg'))menu.prepend(icon('home'));
        if(nav.id==='module-nav'){
            document.addEventListener('pointerdown',e=>{
                if(!nav.parentElement.contains(e.target)&&menu.getAttribute('aria-expanded')==='true')menu.click();
            });
        }
    }
    root.append(modal,dock);
}

return {screens,draw,icon,markCurrent};
})();
