// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
const gameEventNames={native_ban:'游戏内封禁',join:'加入',leave:'离开',kill:'玩家击杀',death:'死亡',role:'游戏角色',team:'阵营',zone:'进入区域',
    admin:'管理员保护',invulnerable:'无敌状态',round:'回合',warhead:'阿尔法核弹头',decontamination:'轻收容净化',power:'已激活发电机'};
const gameStateLabels={round:{waiting:'未开始',started:'已开始'},warhead:{sync:'同步中',enabled:'可启动',disabled:'已停用',restarting:'重启中',active:'倒计时中',detonated:'已引爆'},
    decontamination:{sync:'同步中',preparing:'准备中',started:'净化开始',evacuating:'疏散中',closed:'已关闭',locked:'已锁定',disabled:'已停用'}};
function gameStateLabel(kind,state){return state==='unavailable'?'未上报':gameStateLabels[kind]?.[state]||state;}
function gameEventDetail(row){
    if(!row.player)return gameStateLabel(row.kind,row.state);
    return eventParts(row,playerLabel).join('');
}
function eventParts(row,player){
    const parts=[player(row.player,row.nickname)];
    if(row.kind==='kill'&&row.other_player)parts.push(' 击杀 ',player(row.other_player,row.other_nickname));
    else if(row.kind==='kill')parts.push(' 击杀目标未上报');
    else if(row.kind==='death'&&row.player===row.other_player)parts.push(' 自我死亡');
    else if(row.kind==='death'&&row.other_player)parts.push(' 死亡，关联 ',player(row.other_player,row.other_nickname));
    if(row.state){
        let label=row.state;
        if(row.kind==='zone')label={light:'轻收容区',heavy:'重收容区',entrance:'入口区'}[row.state];
        if(row.kind==='admin'||row.kind==='invulnerable')label=row.state==='on'?'开启':'关闭';
        parts.push(' · '+label);
    }
    return parts;
}
function renderArchiveGameEvent(row){
    const entry=textNode('article','','archive-entry');
    entry.append(textNode('strong',gameEventNames[row.kind]||row.kind),textNode('p',gameEventDetail(row)),
        textNode('small',[row.server_name,timeLabel(row.at),'事件 #'+row.id].join(' · ')));
    return entry;
}
function eventPlayerLink(identity,nickname){
    const uid=playerUid(identity);
    if(!(state.view.reviewer||has('penalty.read')))return textNode('span',playerLabel(identity,nickname));
    const button=textNode('button',playerLabel(identity,nickname),'uid-log-link');
    button.type='button';
    button.title='查看玩家档案';
    button.onclick=()=>openPlayerArchive(uid,button,{...directorySource('classified'),nickname},'events');
    return button;
}
function timelineDetail(row){
    if(!row.player)return [textNode('span',gameEventDetail(row))];
    const detail=document.createElement('div');
    detail.append(...eventParts(row,eventPlayerLink));
    return [detail];
}
function gameLogScope(scope){return (scope==='site'?'全站游戏日志':'授权逻辑服的游戏日志')+' · 昵称取自来源服最近上报，身份以 UID 为准';}
const gameLogs={request:0,next:null,query:null,rows:[],mode:'important',important:[]};
function logFilters(){
    const important=gameLogs.mode==='important';
    const entries=Object.entries(gameEventNames).filter(([key])=>!important||gameLogs.important.includes(key));
    options('gameLogKind',[[ '',important?'所有重要事件':'全部事件'],...entries]);
    for(const btn of el('gameLogViews').querySelectorAll('button'))
        btn.setAttribute('aria-pressed',String(btn.dataset.mode===gameLogs.mode));
    set('gameLogHint',important?'只看游戏内封禁、玩家进出、击杀、死亡、管理员保护、无敌状态、回合、核弹头、轻收容净化和发电机变化。':'包含重要事件，以及角色、阵营和区域变化。');
}
el('gameLogViews').onclick=event=>{
    const btn=event.target.closest('button[data-mode]');
    if(!btn||btn.dataset.mode===gameLogs.mode)return;
    gameLogs.mode=btn.dataset.mode;
    loadGameLogs();
};
async function loadGameLogs(append=false){
    const run=++gameLogs.request,view=state.view;
    if(!append){
        logFilters();
        gameLogs.rows=[];gameLogs.next=null;
        el('gameLogRows').replaceChildren();
    }
    if(!append&&value('gameLogFrom')&&value('gameLogTo')&&value('gameLogFrom')>value('gameLogTo')){
        set('gameLogStatus','起始时间不能晚于结束时间。');
        el('gameLogMore').hidden=true;return;
    }
    if(!append){
        const participant=value('gameLogUid');
        gameLogs.query=new URLSearchParams({view:gameLogs.mode,server:value('gameLogServer'),kind:value('gameLogKind')});
        if(participant)gameLogs.query.set(/^[0-9]+(?:@classified)?$/.test(participant)?'player':'nickname',participant);
        for(const [key,id] of [['from','gameLogFrom'],['to','gameLogTo']])if(value(id))gameLogs.query.set(key,new Date(value(id)).toISOString());
        // Each view has its own cursor and result set.
    }
    const query=new URLSearchParams(gameLogs.query);
    if(append&&gameLogs.next)query.set('before',gameLogs.next);
    set('gameLogStatus','正在查询游戏日志…');
    el('gameLogMore').hidden=true;
    try{
        const result=await call('admin/game-logs?'+query);
        if(state.active!=='gameLogs'||state.view!==view||gameLogs.request!==run)return;
        options('gameLogServer',[['','全部授权逻辑服'],...result.servers.map(row=>[row.id,row.name])]);
        gameLogs.important=result.importantKinds;
        if(!append)logFilters();
        set('gameLogScope',gameLogScope(result.scope));
        set('gameLogStatus',(gameLogs.mode==='important'?'重要日志':'全部日志')+' · 已显示 '+(gameLogs.rows.length+result.rows.length)+' 条');
        gameLogs.next=result.next;
        gameLogs.rows.push(...result.rows);
        tableAt('gameLogRows',['时间','逻辑服','事件','详情'],gameLogs.rows.map(row=>[timeLabel(row.at),row.server_name,
            gameEventNames[row.kind]||row.kind,[...timelineDetail(row),textNode('small','事件 #'+row.id)]]),gameLogs.mode==='important'?'未找到重要事件，可切换到「全部日志」查看日常活动。':'此范围内没有符合条件的游戏日志。');
        el('gameLogMore').hidden=!gameLogs.next;
    }catch(error){
        if(state.active==='gameLogs'&&state.view===view&&gameLogs.request===run)set('gameLogStatus',error.message);
    }
}
function localMinute(at){
    const d=new Date(at);
    return new Date(at-d.getTimezoneOffset()*60000).toISOString().slice(0,16);
}
for(const button of document.querySelectorAll('[data-hours]'))button.onclick=()=>{
    el('gameLogFrom').value=localMinute(Date.now()-Number(button.dataset.hours)*3600000);
    el('gameLogTo').value='';
    el('gameLogForm').requestSubmit();
};
el('clearGameLogs').onclick=()=>{
    for(const id of ['gameLogServer','gameLogUid','gameLogKind','gameLogFrom','gameLogTo'])el(id).value='';
    el('gameLogForm').requestSubmit();
};
action('gameLogForm',()=>loadGameLogs(),true);
el('gameLogMore').onclick=()=>{if(gameLogs.next)loadGameLogs(true);};
el('fromGameLogToAudit').onclick=()=>openScreen('siteAudit');
