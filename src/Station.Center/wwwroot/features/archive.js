// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
function punishmentStatus(row){
    return row.revoked?(row.kind==='ban'?'已解封':'已撤销'):row.expires&&Date.parse(row.expires)<=Date.now()?'已到期':
        row.counted===false?'保留历史，已停止计数':'有效';
}
function punishmentType(row){
    return row.global?'全局封禁':row.branch_batch?'分服组封禁':row.coop_batch?'合作组封禁':row.ban_group?'组封禁 · '+row.ban_group:row.kind==='ban'?'单服封禁':'警告';
}
function punishmentReason(row){
    return [textNode('p',row.original),...(row.imported?[textNode('small','老服封禁 · 操作人与时间为导入信息')]:[]),...(row.english?[textNode('small','机器自动翻译，仅供参考 · '+row.english)]:[])];
}
function renderArchiveEntry(row){
    const entry=textNode('article','','archive-entry');
    const head=document.createElement('header');
    const status=punishmentStatus(row);
    head.append(textNode('strong',punishmentType(row)),textNode('span',status==='有效'?'记录有效':status,'tag'));
    entry.append(head,textNode('small',['来源服 '+row.server_name,row.actor_name&&
        (row.imported?'导入人 ':'操作人 ')+row.actor_name].filter(Boolean).join(' · ')),
        ...punishmentReason(row),textNode('small',(row.imported?'导入时间 ':'处罚时间 ')+timeLabel(row.at)),
        textNode('small',(row.revoked?'原定到期时间 ':'到期时间 ')+(row.expires?timeLabel(row.expires):'永久')));
    if(row.revoked)entry.append(textNode('small',(row.kind==='ban'?'解封时间 ':'撤销时间 ')+timeLabel(row.revoked)+
        (row.revoker_name?' · '+row.revoker_name:'')));
    if(state.view.platform&&row.id)entry.append(removePenaltyButton(row,row.id,async()=>{
        if(openArchive)await loadPlayerArchive(openArchive,false);
        if(state.active==='playerHistory')await loadPlayerDirectory();
        if(state.active==='bans')await communityRows();
    }));
    return entry;
}
let openArchive;
function openPlayerArchive(uid,trigger,source,initial='penalties'){
    const draft={uid,trigger,source,page:state.active,view:state.view,request:null,next:null};
    openArchive?.request?.abort();
    openArchive=draft;
    set('archiveTitle',(source.game==='classified'?playerLabel(uid,source.nickname):uid)+' · 玩家档案');
    set('archiveScope','');
    el('archiveKind').value='';
    el('archiveView').value=initial;
    el('archiveViewField').hidden=source.game!=='classified'||!(state.view.platform||state.view.reviewer||has('audit.read'));
    el('onlineArchive').showModal();
    loadPlayerArchive(draft);
}
async function loadPlayerArchive(draft,append=false){
    draft.request?.abort();
    const request=new AbortController();
    draft.request=request;
    const events=['events','important'].includes(value('archiveView'));
    const query=new URLSearchParams({player:draft.uid});
    if(events)query.set('view',value('archiveView')==='important'?'important':'all');
    el('archiveKindField').hidden=events;
    if(!events){
        query.set('kind',value('archiveKind'));
        if(draft.source.server)query.set('server',draft.source.server);
        else if(draft.source.game)query.set('game',draft.source.game);
    }
    if(append&&draft.next){
        if(events)query.set('before',draft.next);
        else{query.set('beforeAt',draft.next.at);query.set('beforeId',draft.next.id);}
    }
    if(!append){
        el('archiveRows').replaceChildren();
        draft.next=null;
    }
    set('archiveStatus','正在加载档案…');
    el('archiveMore').hidden=true;
    try{
        const result=await api('/workspace/admin/'+(events?'game-logs':'player-archive')+'?'+query,undefined,request.signal);
        if(openArchive!==draft||draft.request!==request)return;
        set('archiveScope',events?gameLogScope(result.scope):archiveScopeLabel(result.scope));
        set('archiveStatus',!append&&!result.rows.length?(events?'此范围内没有该 UID 的游戏事件。':'此范围内没有符合条件的处罚记录。'):'');
        el('archiveRows').append(...result.rows.map(events?renderArchiveGameEvent:renderArchiveEntry));
        draft.next=result.next;
        el('archiveMore').hidden=!draft.next;
    }catch(error){
        if(openArchive!==draft||draft.request!==request)return;
        if(error.status===401||error.status===403){el('archiveRows').replaceChildren();set('archiveScope','');draft.next=null;}
        const retry=error.status!==401&&error.status!==403;
        set('archiveStatus',retry?'档案加载失败。':error.message);
        if(retry)el('archiveStatus').append(' ',operationButton('重试',()=>loadPlayerArchive(draft,append)));
    }
}
el('closeArchive').onclick=()=>el('onlineArchive').close();
el('onlineArchive').addEventListener('close',()=>{
    if(el('onlineArchive').open)return;
    const draft=openArchive;
    openArchive=null;
    draft?.request?.abort();
    el('archiveRows').replaceChildren();
    if(!draft||state.active!==draft.page||state.view!==draft.view)return;
    if(draft.page==='online'&&draft.source.server===value('onlineServer')){
        // A roster refresh may have replaced the button after dialog.close().
        const current=Array.from(el('onlineRows').querySelectorAll('[data-archive-uid]'))
            .find(item=>item.dataset.archiveUid===String(draft.uid));
        (current||el('onlineSearch')).focus({preventScroll:true});
    }else if(draft.trigger.isConnected)draft.trigger.focus({preventScroll:true});
});
el('archiveKind').onchange=()=>{if(openArchive)loadPlayerArchive(openArchive);};
el('archiveView').onchange=()=>{if(openArchive)loadPlayerArchive(openArchive);};
el('archiveMore').onclick=()=>{if(openArchive?.next)loadPlayerArchive(openArchive,true);};
function archiveScopeLabel(scope){
    const workspace=state.view.workspace?.name;
    return scope==='site'?'全站审核范围':(workspace?workspace+' · ':'')+'授权逻辑服及适用的全局封禁';
}
const directoryGames={classified:'Classified Site',scpsl:'Secret Laboratory'};
const directory={request:null,view:null,query:null,next:null,rows:[]};
function directorySource(game){
    return {game,server:(state.view.platform||state.view.reviewer)?null:state.view.servers.find(server=>server.game_kind===game)?.id};
}
async function openPlayerDirectory(){
    const games=(state.view.platform||state.view.reviewer)?Object.keys(directoryGames):Array.from(new Set(state.view.servers.map(server=>server.game_kind)));
    const choices=games.map(game=>[game,directoryGames[game]||game]);
    if(state.view.platform||state.view.reviewer)choices.unshift(['','全部游戏']);
    options('historyServer',choices);
    el('historyServerField').hidden=choices.length<2;
    if(directory.view?.workspace?.id!==state.view.workspace?.id)el('historyIdentity').value='';
    await loadPlayerDirectory();
}
async function loadPlayerDirectory(append=false){
    directory.request?.abort();
    const request=new AbortController(),view=state.view,source=directorySource(value('historyServer'));
    directory.request=request;
    directory.view=view;
    if(!append){
        directory.query=new URLSearchParams({q:value('historyIdentity')});
        if(source.server)directory.query.set('server',source.server);
        else if(source.game)directory.query.set('game',source.game);
        directory.rows=[];
        directory.next=null;
        el('historyRows').replaceChildren();
        set('directoryScope','');
    }
    labelPlayerInput(el('historyIdentity'),source.game);
    if(source.game!=='scpsl'){
        el('historyIdentity').labels[0].firstChild.textContent=source.game?'昵称或 UID':'昵称、UID 或游戏账号';
        el('historyIdentity').inputMode='text';
    }
    el('historyIdentity').placeholder=source.game==='scpsl'?'输入游戏账号或留空浏览':'输入昵称、UID 或留空浏览';
    const query=new URLSearchParams(directory.query);
    if(append&&directory.next){query.set('beforeAt',directory.next.at);query.set('beforeGame',directory.next.game);query.set('beforePlayer',directory.next.player);}
    set('directoryStatus','正在查询玩家…');
    el('directoryMore').hidden=true;
    try{
        const result=await api('/workspace/admin/player-directory?'+query,undefined,request.signal);
        if(state.active!=='playerHistory'||state.view!==view||directory.request!==request)return;
        directory.rows.push(...result.rows);
        directory.next=result.next;
        set('directoryStatus','');
        set('directoryScope',archiveScopeLabel(result.scope));
        tableAt('historyRows',['昵称与 UID／账号','游戏','警告','封禁','最近记录','操作'],directory.rows.map(row=>{
            const uid=playerUid(row.player),button=textNode('button','全局档案');
            button.onclick=()=>openPlayerArchive(uid,button,{...directorySource(row.game_kind),nickname:row.nickname});
            return [playerLabel(uid,row.nickname),directoryGames[row.game_kind]||row.game_kind,row.warnings,row.bans,timeLabel(row.at),button];
        }),'此范围内没有匹配的玩家记录。');
        el('directoryMore').hidden=!directory.next;
    }catch(error){
        if(state.active!=='playerHistory'||state.view!==view||directory.request!==request)return;
        if(error.status===403||error.status===401){el('historyRows').replaceChildren();set('directoryScope','');directory.next=null;}
        set('directoryStatus',error.message);
        if(error.status!==403&&error.status!==401)el('directoryStatus').append(' ',operationButton('重试',()=>loadPlayerDirectory(append)));
    }
}
action('historyForm',()=>loadPlayerDirectory(),true);
el('historyServer').onchange=()=>loadPlayerDirectory();
el('directoryMore').onclick=()=>{if(directory.next)loadPlayerDirectory(true);};

