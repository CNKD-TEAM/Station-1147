// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
function toolPath(kind=value('toolKind')){
    return '/api/servers/'+encodeURIComponent(value('toolServer'))+'/'+actions[kind][1];
}
function penaltyReasonCells(row){
    const cells=[textNode('div',row.original,'penalty-original')];
    if(row.english){
        const translation=textNode('small','','penalty-english');
        translation.append(textNode('span','【机器自动翻译，仅供参考】'),document.createTextNode(row.english));
        cells.push(translation);
    }else if(row.translation_status==='failed')cells.push(textNode('small','自动翻译失败','penalty-failed'));
    else if(row.translation_status==='pending')cells.push(textNode('small','正在翻译…'));
    return cells;
}
function penaltyTime(value){
    const time=textNode('time','','penalty-clock');
    time.dateTime=value;
    for(const [i,part] of timeLabel(value).split(' ').entries()){
        if(i)time.append(' ');
        time.append(textNode('span',part));
    }
    return time;
}
function penaltyExpiry(row){
    if(!row.expires)return row.revoked?'原定永久':'永久';
    const cells=[penaltyTime(row.expires)];
    let seconds=Math.round((Date.parse(row.expires)-Date.parse(row.at))/1000);
    if(!row.imported&&seconds>0){
        let duration='';
        for(const [n,label] of [[86400,'天'],[3600,'小时'],[60,'分钟'],[1,'秒']]){
            if(seconds>=n)duration+=Math.floor(seconds/n)+label;
            seconds%=n;
        }
        cells.push(textNode('small','原定时长 '+duration));
    }
    return cells;
}
function penaltyState(row){
    const label=row.revoked&&row.kind==='ban'?'已解封':punishmentStatus(row);
    const cells=[textNode('span',label,label==='有效'?'tag online':'tag')];
    if(row.revoked){
        const ended=textNode('small','','penalty-ended');
        ended.append(textNode('span',row.kind==='ban'?'解封时间':'撤销时间'),penaltyTime(row.revoked));
        if(row.revoker_name)ended.append(textNode('span',row.kind==='ban'?'解封人':'撤销人'),textNode('b',row.revoker_name));
        cells.push(ended);
    }
    return cells;
}
let penaltyExpiryTimer,translationTimer,recordsVersion=0;
let recordPages=[null],recordNext=null,searchTimer;
function historyPath(kind){
    const params=new URLSearchParams({browse:'1',q:value('recordSearch'),status:value('recordStatus')});
    const cursor=recordPages[recordPages.length-1];
    if(cursor){params.set('beforeAt',cursor.at);params.set('beforeId',cursor.id);}
    return toolPath(kind)+'?'+params;
}
function filterRecords(delay=0,paging=false){
    clearTimeout(searchTimer);
    clearTimeout(penaltyExpiryTimer);
    clearTimeout(translationTimer);
    ++recordsVersion;
    if(!paging)recordPages=[null];
    recordNext=null;
    el('historyPages').hidden=true;
    el('toolRows').replaceChildren();
    set('recordCount','正在查找…');
    el('clearRecordFilters').hidden=!value('recordSearch')&&!value('recordStatus');
    const kind=value('toolKind'),server=value('toolServer');
    searchTimer=setTimeout(()=>refreshPenaltyRows(kind,server),delay);
    if(paging)el('historyFilters').scrollIntoView({block:'start'});
}
el('recordSearch').oninput=()=>filterRecords(260);
el('recordStatus').onchange=()=>filterRecords();
el('clearRecordFilters').onclick=()=>{
    el('recordSearch').value='';
    el('recordStatus').value='';
    filterRecords();
};
el('recordNext').onclick=()=>{
    if(recordNext){recordPages.push(recordNext);filterRecords(0,true);}
};
el('recordPrev').onclick=()=>{
    if(recordPages.length>1){recordPages.pop();filterRecords(0,true);}
};
function showingRecords(kind,server){
    return state.active==='tools'&&value('toolServer')===server&&value('toolKind')===kind;
}
// Update the records alone so a translation never clears an unfinished penalty form.
async function refreshPenaltyRows(kind,server,attempt=0){
    if(!showingRecords(kind,server))return;
    const version=++recordsVersion;
    try{
        const rows=await api(historyPath(kind));
        if(version===recordsVersion&&showingRecords(kind,server))renderTool(kind,rows,server,attempt);
    }catch(error){
        if(version!==recordsVersion||!showingRecords(kind,server))return;
        if(error.status===401||error.status===403){el('toolRows').replaceChildren();el('historyPages').hidden=true;}
        set('recordCount','查询失败，请重试');
        set('status',error.message);
    }
}
document.addEventListener('station:translation-retry',event=>{
    if(state.active==='tools'&&value('toolServer')===event.detail)
        refreshPenaltyRows(value('toolKind'),event.detail);
});
function renderTool(kind,page,server,attempt=0){
    const data=page.rows;
    recordNext=page.next;
    clearTimeout(penaltyExpiryTimer);
    clearTimeout(translationTimer);
    const game=serverGame(server);
    const headers=[game==='classified'?'昵称与 UID':'游戏账号','类型','理由','操作人','处罚时间','到期时间','状态','操作'];
    let next=Infinity;
    tableAt('toolRows',headers,data.map(row=>{
        const type=row.kind||'warning',ban=type==='ban',remote=row.source&&row.source!==server;
        const player=playerLabel(row.player,row.nickname);
        const actions=[];
        if(has('penalty.read')){
            const archive=operationButton('全局档案',()=>openPlayerArchive(playerUid(row.player),archive,{server,game,nickname:row.nickname}));
            actions.push(archive);
        }
        if(!remote&&row.translation_status==='failed'&&state.view.workspace?.owns){
            actions.push(operationButton('重新翻译',async()=>{
                const reply=await api('/workspace/admin/translation-retry/'+encodeURIComponent(server)+
                    '?penaltyId='+encodeURIComponent(row.id),{});
                set('status',reply.queued?'已提交补译，不改变处罚状态。':'记录已更新。');
                await refreshPenaltyRows(kind,server);
            }));
        }
        const expired=row.expires&&Date.parse(row.expires)<=Date.now();
        if(row.expires&&!row.revoked&&!expired)next=Math.min(next,Date.parse(row.expires));
        if(state.view.platform&&row.id)actions.push(removePenaltyButton(row,row.id,()=>refreshPenaltyRows(kind,server)));
        const verb=row.branch_batch?'解除同批分服封禁':row.coop_batch?'仅本服解封':ban?'解除封禁':'撤销警告';
        if(row.revoked||expired){
            if(!actions.length)actions.push(textNode('small','仅供查阅'));
        }else if(remote)actions.push(textNode('small','请在来源服撤销'));
        else if(!(row.can_revoke??has(type+'.revoke')))actions.push(textNode('small','无'+verb+'权限'));
        else actions.push(operationButton(verb,async()=>{
            await serverApi(server,'revoke',{penaltyId:row.id,player:row.player});
            await refreshPenaltyRows(kind,server);
            set('status',player+(ban?' 的这条封禁已解除':' 的这条警告已撤销'));
        },'确认对 '+player+' '+verb+'？'));
        if(row.coop_batch&&!row.revoked&&!expired&&has('ban.sync')&&(row.can_revoke??has('ban.revoke'))){
            actions.push(operationButton('合作组解封',async()=>{
                const {scope}=await serverApi(server,'ban-scope');
                if(!scope?.revoke||scope.group!==row.coop_group)throw Error('当前权限或合作组已变化，请在各服单独解封。');
                if(!await StationFeedback.decide('解除同批封禁','为 '+player+' 解除同一批封禁？涉及 '+scope.names.join('、')+'。其他封禁仍保留。'))return;
                await serverApi(server,'revoke',{penaltyId:row.id,player:row.player,cooperation:scope});
                await refreshPenaltyRows(kind,server);
                set('status','已解除该批合作组封禁。');
            }));
        }
        const operator=remote?'来源服管理员':row.automatic?'警告规则自动处置':
            (row.imported?'导入人 · ':'')+(row.actor_name||'未记录');
        return [player,[textNode('span',row.branch_batch?'分服组封禁':row.coop_batch?'合作组封禁':ban?'本服封禁':remote?'同步警告':'警告'),
            ...(remote?[textNode('small',row.server_name||row.source)]:[])],
            penaltyReasonCells(row),operator,[...(row.imported?['导入于 ']:[]),penaltyTime(row.at)],
            penaltyExpiry(row),penaltyState(row),actions];
    }),value('recordSearch')||value('recordStatus')?'暂无匹配记录。':'当前暂无记录。');
    el('historyFilters').hidden=false;
    set('recordHeading',kind==='warnings'?'警告记录':'处罚记录');
    const number='第 '+recordPages.length+' 页';
    set('recordCount',number+' · '+data.length+' 条');
    el('historyPages').hidden=recordPages.length===1&&!recordNext;
    set('recordPage',number);
    el('recordPrev').disabled=recordPages.length===1;
    el('recordNext').disabled=!recordNext;
    if(attempt<12&&data.some(row=>row.translation_status==='pending'))
        translationTimer=setTimeout(()=>refreshPenaltyRows(kind,server,attempt+1),Math.min(10000,2000*(attempt+1)));
    if(Number.isFinite(next))penaltyExpiryTimer=setTimeout(()=>{
        if(showingRecords(kind,server))refreshPenaltyRows(kind,server,attempt);
    },Math.min(2147483647,Math.max(0,next-Date.now()+50)));
}
let penaltyTemplates=[];
const toolTime=StationDuration.mount(el('toolDuration'));
function renderPenaltyTemplates(){
    toolTime.preset(null);
    const kind=value('penaltyKind');
    loadBanScope('toolBanScope',value('toolServer'),kind==='ban'&&!el('penaltyForm').hidden);
    options('penaltyTemplate',[['','手动填写'],...penaltyTemplates.filter(row=>row.kind==='both'||row.kind===kind)
        .map(row=>[row.id,(row.tag?row.tag+' · ':'')+row.body])]);
}
async function loadTool(){
    ++recordsVersion;
    clearTimeout(translationTimer);
    clearTimeout(penaltyExpiryTimer);
    const kind=value('toolKind');
    const server=value('toolServer');
    const run=++state.generation;
    el('historyFilters').hidden=true;
    el('toolRows').replaceChildren();
    clearTimeout(searchTimer);
    recordPages=[null];recordNext=null;
    el('historyPages').hidden=true;
    el('recordSearch').value='';
    el('recordStatus').value='';
    el('clearRecordFilters').hidden=true;
    if(!kind||!server)return;
    labelPlayerInput(el('penaltyPlayer'),serverGame(server));
    const issue=kind==='penalties'&&has('warning.issue','ban.issue');
    toolTime.reset();
    if(issue)serverApi(server,'durations').then(rows=>{if(run===state.generation)toolTime.shortcuts(rows[0]?.duration_presets);}).catch(()=>{});
    el('penaltyForm').hidden=!issue;
    loadBanScope('toolBanScope',server,false);
    options('penaltyKind',[...(has('warning.issue')?[['warning','警告']]:[]),...(has('ban.issue')?[['ban','封禁']]:[])]);
    const [data,templates]=await Promise.all([kind==='warnings'||has('penalty.read')?api(historyPath(kind)):[],issue?serverApi(server,'templates'):[]]);
    if(run!==state.generation||state.active!=='tools')return;
    penaltyTemplates=templates;
    renderPenaltyTemplates();
    if(kind==='warnings'||has('penalty.read'))renderTool(kind,data,server);
}
action('loadTool',loadTool);
for(const key of ['toolServer','toolKind'])el(key).addEventListener('change',()=>loadTool().catch(error=>set('status',error.message)));
let pendingPenalty;
el('penaltyKind').addEventListener('change',renderPenaltyTemplates);
el('penaltyTemplate').addEventListener('change',()=>{
    const template=penaltyTemplates.find(row=>row.id===value('penaltyTemplate'));
    toolTime.preset(template);
    if(template)el('penaltyReason').value=template.body;
});
action('penaltyForm',async()=>{
    const template=penaltyTemplates.find(row=>row.id===value('penaltyTemplate'));
    const body={player:value('penaltyPlayer'),kind:value('penaltyKind'),original:value('penaltyReason'),
        ...selectedBanScope('toolBanScope',value('toolServer')),
        duration:toolTime.read(),templateId:template?.id,templateVersion:template?.version};
    const key=value('toolServer')+JSON.stringify(body);
    if(pendingPenalty?.key!==key)pendingPenalty={key,id:crypto.randomUUID()};
    await api(toolPath('penalties'),{...body,requestId:pendingPenalty.id});
    pendingPenalty=null;
    el('penaltyReason').value='';
    await loadTool();
    set('status','处罚已登记');
},true);
let banGroups=[];
let groupLoad=0;
async function loadBanGroups(selected){
    banGroups=await call('admin/ban-groups');
    if(state.active!=='banGroups')return;
    options('banGroup',[['','新建服务器组'],...banGroups.map(group=>[group.id,group.name])]);
    if(selected)el('banGroup').value=selected;
    await renderBanGroup();
}
async function renderBanGroup(){
    const run=++groupLoad;
    const group=banGroups.find(row=>row.id===value('banGroup'));
    const host=el('banGroupContent');
    host.replaceChildren();
    const names=state.view.servers;
    const editing=operationEditor(host,group?'编辑服务器组':'创建服务器组',[
        ['name','组名','text',{required:true,maxLength:70,value:group?.name||''}]
    ],async fields=>{
        const servers=Array.from(members.querySelectorAll('input:checked'),item=>item.value);
        if(!servers.length)throw Error('请选择逻辑服');
        if(group&&!await StationFeedback.decide('保存并同步','保存后的组封禁会应用到新的成员服。继续？'))return;
        const result=await call('admin/ban-groups',{id:group?.id,name:fields.name.value.trim(),servers});
        await loadBanGroups(result.id);
        set('status','服务器组已保存');
    });
    const members=document.createElement('div');
    members.className='checks';
    for(const server of names){
        const [wrapper]=operationSearchField(server.id,server.name+' · '+server.game_kind,'checkbox',
            {checked:group?.servers.includes(server.id)||false,value:server.id});
        members.append(wrapper);
    }
    editing.name.form.insertBefore(members,editing.name.form.querySelector('button'));
    if(!group)return;
    let pending=null;
    const banForm=operationEditor(host,'登记服务器组封禁',[
        ['player','玩家 UID','text',{required:true,maxLength:128}],
        ['original','处罚说明','textarea',{required:true,maxLength:1000}],
        ['expires','到期时间（留空为永久）','datetime-local']
    ],async fields=>{
        const data={action:'ban',player:fields.player.value.trim(),original:fields.original.value.trim(),
            expires:fields.expires.value?new Date(fields.expires.value).toISOString():null};
        const key=JSON.stringify(data);
        if(pending?.key!==key)pending={key,id:crypto.randomUUID()};
        if(!await StationFeedback.decide('执行组封禁','将本条封禁应用于 '+group.name+' 的 '+group.servers.length+' 个成员服？'))return;
        await call('admin/ban-groups/'+group.id+'/penalties',{...data,requestId:pending.id});
        await renderBanGroup();
        set('status','组封禁已登记');
    },'确认封禁');
    labelPlayerInput(banForm.player,group.game_kind);
    const rows=await call('admin/ban-groups/'+group.id+'/penalties');
    if(state.active!=='banGroups'||run!==groupLoad)return;
    showOperationTable(host,['玩家','处罚说明','操作人','处罚时间','到期时间','状态','操作'],rows.map(row=>[
        playerLabel(row.player,row.nickname),penaltyReasonCells(row),row.actor_name||'未记录',
        timeLabel(row.at),penaltyExpiry(row),penaltyState({...row,kind:'ban'}),
        row.revoked||row.expires&&Date.parse(row.expires)<=Date.now()?'仅供查阅':operationButton('解除组封禁',async()=>{
            await call('admin/ban-groups/'+group.id+'/penalties',{action:'revoke',penaltyId:row.id});
            await renderBanGroup();
            set('status','组封禁已解除');
        },'确认解除这条组封禁？')
    ]),'该服务器组暂无封禁。');
}
el('banGroup').addEventListener('change',()=>renderBanGroup().catch(error=>set('status',error.message)));
