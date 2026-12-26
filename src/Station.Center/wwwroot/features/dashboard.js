// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
function quickAction(title,hint,handler){
    const button=document.createElement('button');
    button.type='button';
    const content=document.createElement('span');
    content.append(textNode('strong',title),textNode('small',hint));
    button.append(content);
    button.onclick=handler;
    return button;
}
async function loadHome(){
    set('title',el('contextName').textContent||'工作台');
    const model=state.view;
    showDuties(model);
    stationQuickGrid(model);
    el('homeActivity').hidden=true;
    set('accessHelp',model.role==='member'&&model.workspace&&!model.servers.length?'当前权限组未分配逻辑服，请联系该空间的服主。':'');
    renderOwnerSetup(model);
    el('attention').hidden=true;el('jumpStatus').hidden=true;
    set('scopeHeading',el('contextName').textContent+'　/　'+el('contextRole').textContent);
    set('attentionSummary',model.platform?'正在读取全站概况…':'');
    if(!model.platform)renderAttention(model.servers,false);
    el('homeActions').replaceChildren();
    if(model.platform){
        const [data,audit]=await Promise.all([api('/api/platform/overview'),call('admin/audit')]);
        if(state.active!=='home'||state.view!==model)return;
        renderAttention(data.servers,true);
        const alerts=data.servers.filter(server=>!['online','stopped'].includes(nodeStatus(server))).length;
        metrics('summary',[['纳管逻辑服',data.servers.length],['需检查节点',alerts],['待审核提案',data.totals.proposals],['待处理申诉',data.totals.appeals]]);
        const cards=[['排查节点',alerts+' 个节点或插件待检查','platform'],['服主空间','查看账号与纳管逻辑服','workspaces'],['查看告警','故障和异常管理操作','alerts'],['管理账号','管理角色、启停和登录会话','accounts'],
            ['站点配置','登录策略、邮件和维护','siteSettings'],['查审计记录','按人员、服务器和时间筛选','siteAudit']];
        if(model.reviewer)cards.push(['审核封禁',data.totals.proposals+' 条待审核','review'],['处理申诉',data.totals.appeals+' 条待处理','appeals']);
        el('homeActions').replaceChildren(...cards.map(([title,hint,page])=>quickAction(title,hint,()=>openScreen(page))));
        el('homeActivity').hidden=false;
        tableAt('homeEvents',['时间','操作者','操作'],audit.rows.slice(0,5).map(row=>[
            timeLabel(row.at),row.actor_name||row.actor,auditOperation(row.operation)
        ]),'暂无站点审计记录。');
        return;
    }
    const cards=[];
    if(model.reviewer)cards.push(['审核全局提案','检查证据、历史与申请',()=>openScreen('review')],['处理申诉','查看未处理工单',()=>openScreen('appeals')]);
    const owns=model.workspace?.owns;
    if(owns)cards.push([model.servers.length?'管理节点':'接入第一台游戏服',model.servers.length+' 个逻辑服',
        ()=>{openScreen('servers');if(!model.servers.length)el('serverName').focus();}],
        ['邀请或授权成员',model.members.length+' 位管理成员',()=>openScreen('team')]);
    else if(model.role==='member'&&!model.workspace)cards.push(['选择管理范围',model.choices.length+' 个可用服主管理范围',()=>el('contextChoice').focus()]);
    else if(model.workspace)cards.push(['查看授权游戏服',model.servers.length+' 个逻辑服',()=>openScreen('servers')]);
    if(el('nav').querySelector('[data-page=online]'))cards.push(['查看在线玩家','名单、位置和游戏指令回执',()=>openScreen('online')]);
    if(el('nav').querySelector('[data-page=tools]'))cards.push(['治理与日志','处罚、警告和操作记录',()=>openScreen('tools')]);
    if(el('nav').querySelector('[data-page=operations]'))cards.push(['逻辑服管理','规则、合作同步和节点运维',()=>openScreen('operations')]);
    if(canOpen('alerts'))cards.push(['运维告警','查看本空间的问题与处理状态',()=>openScreen('alerts')]);
    if(el('nav').querySelector('[data-page=siteAudit]'))cards.push(['本服审查审计','查看授权范围内的管理操作',()=>openScreen('siteAudit')]);
    el('homeActions').replaceChildren(...cards.map(([title,hint,handler])=>quickAction(title,hint,handler)));
}

el('goEnroll').onclick=()=>{
    if(!state.view.workspace?.owns)return;
    el('enroll').hidden=false;
    el('enroll').scrollIntoView({block:'center'});el('serverName').focus();
};
el('cancelEnroll').onclick=()=>{el('enroll').hidden=true;el('goEnroll').focus();};
function renderAttention(servers,platform){
    const status=server=>platform?nodeStatus(server):!server.last_poll&&!server.online?'awaiting':
        !server.online?'offline':plannedStop(server)?'stopped':!server.plugin_online?'plugin':
        server.round_state==='unavailable'?'starting':'online';
    const descriptions={offline:'节点失联',plugin:'插件未连接',awaiting:'未接入',starting:'游戏启动中',stopped:'计划停服',online:'运行正常'};
    const priority=Object.keys(descriptions);
    const pending=servers.filter(s=>priority.indexOf(status(s))<4)
        .sort((a,b)=>priority.indexOf(status(a))-priority.indexOf(status(b)));
    const message=!servers.length?(platform?'暂未纳管逻辑服':state.view.role==='owner'?'先接入第一台游戏服':'暂无授权逻辑服'):
        pending.length?pending.length+' 台逻辑服需要检查':'当前没有待检查的节点';
    set('attentionSummary',message);
    el('attention').hidden=!servers.length;
    el('jumpStatus').hidden=!servers.length;
    el('jumpStatus').onclick=()=>el('attention').scrollIntoView({block:'center',behavior:matchMedia('(prefers-reduced-motion: reduce)').matches?'instant':'smooth'});
    set('attentionTitle',pending.length?'待检查 · '+pending.length:'服务器状态');
    el('allServers').onclick=()=>openScreen(platform?'platform':'servers',true);
    const rows=(pending.length?pending:servers).slice(0,5);
    el('attentionRows').replaceChildren(...rows.map(server=>{
        const line=document.createElement('div');
        const key=status(server);
        const label=textNode('span',descriptions[key],'attention-badge '+key);
        const info=document.createElement('div');
        info.append(textNode('strong',server.name),textNode('small',server.last_poll?'最近心跳　'+timeLabel(server.last_poll):'等待节点首次上报'));
        const inspect=textNode('button',platform?'诊断':key==='awaiting'&&state.view.workspace?.owns?'接入与下载':'连接详情');
        inspect.onclick=()=>{
            if(platform){diagnoseServer(server.id);return;}
            selectedInstance=server.id;rememberInstance(server.id);
            el('serverSearch').value='';el('connectionFilter').value='';
            openScreen('servers',true);
            renderServerDirectory();
            renderInstanceStatus(true);
        };
        line.append(StationPortal.icon('fleet'),info,label,inspect);
        if(platform||state.view.workspace?.owns){
            const link=textNode('a','控制台');
            link.href='/v2/fleet.html?server='+encodeURIComponent(server.id);
            line.append(link);
        }
        return line;
    }));
}

function renderOwnerSetup(model){
    const own=model.role==='owner';
    const steps=[['建立管理范围',!!model.workspace,()=>el('spaceName').focus()],
        ['登记逻辑服',model.servers.length>0,()=>{openScreen('servers');el('serverName').focus();}],
        ['确认节点和插件上线',model.servers.some(server=>server.online&&server.plugin_online&&server.round_state!=='unavailable'),()=>openScreen('servers')],
        ['建立权限组',model.groups.some(group=>(group.servers?.length||group.sync_groups?.length)&&group.permissions?.length),()=>{showTeamTab('roles');openScreen('team');}]];
    el('ownerSetup').hidden=!own||steps.every(([,complete])=>complete);
    el('ownerSteps').replaceChildren(...steps.map(([label,complete,handler],index)=>{
        const item=document.createElement('div');
        item.className='setup-step';
        const enabled=index===0||index===3&&!!model.workspace||index>0&&index<3&&steps[index-1][1];
        const control=quickAction(label,complete?'已完成':enabled?'待完成':'等待前一步',handler);
        control.disabled=!enabled||complete;
        item.append(control);
        return item;
    }));
}


// Only persist menu ids. Re-evaluate availability on each change of identity.
function stationQuickGrid(model){
    const nav=el('nav'),host=el('quickGrid');
    const links=new Map([...nav.querySelectorAll('[data-keywords]')].map(a=>[a.dataset.page||a.dataset.route,a]));
    links.delete('home');
    const storage='station.quick.'+model.role+'.'+(model.workspace?.id||'site');
    let saved;
    try{saved=JSON.parse(localStorage.getItem(storage));}catch{}
    const defaults=model.platform?['fleet','review','appeals','bans','alerts','accounts']:['live','bans','fleet','directory','staffRank','tools'];
    const chosen=Array.isArray(saved)?saved.filter(x=>links.has(x)):[];
    const selected=chosen.length?chosen:[...new Set([...defaults,...links.keys()])].filter(k=>links.has(k)).slice(0,6);
    host.parentElement.hidden=!links.size;
    const draw=()=>host.replaceChildren(...selected.map((id,i)=>{
        const b=textNode('button','','quick-link');
        b.append(StationPortal.icon(id),textNode('strong',links.get(id).textContent),textNode('small','›'));
        b.onclick=()=>links.get(id).click();
        return b;
    }));
    draw();
    el('editQuick').onclick=()=>{
        const d=document.createElement('dialog'),items=textNode('div','','pin-items');
        d.className='pin-dialog';
        const close=textNode('button','取消'),save=textNode('button','保存','primary'),info=textNode('p','');
        d.append(textNode('h2','自定义快速访问'),info,items,close,save);
        const picks=selected.slice();
        function sync(){
            info.textContent='按选择顺序排列，已选 '+picks.length+' / 6 项';
            save.disabled=picks.length===0;
            for(const b of items.children){
                const n=picks.indexOf(b.dataset.id);
                b.setAttribute('aria-pressed',String(n>=0));b.firstChild.textContent=n<0?'＋':String(n+1);
                b.disabled=n<0&&picks.length>=6;
            }
        }
        for(const [id,a] of links){
            const b=textNode('button','');b.dataset.id=id;
            b.append(textNode('span',''),a.textContent);items.append(b);
            b.onclick=()=>{const n=picks.indexOf(id);if(n>=0)picks.splice(n,1);else picks.push(id);sync();};
        }
        sync();close.onclick=()=>d.close();
        save.onclick=()=>{
            selected.splice(0,selected.length,...picks);
            try{localStorage.setItem(storage,JSON.stringify(selected));}catch{set('status','当前浏览器无法保留快捷方式。');}
            draw();d.close();
        };
        d.onclose=()=>d.remove();el('console').append(d);d.showModal();
    };
}
