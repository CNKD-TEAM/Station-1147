// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
const live = { players:[], locations:[], selected:null, polling:false };
const nativeAllowed=player=>!player.Protected||state.view?.workspace?.owns||has('member.override');
const liveStates = { queued:'已排队',sent:'已送达，等待回执',invoked:'游戏已调用原生操作',expired:'指令过期',
    unknown:'未收到执行结果',protected:'目标受保护',target_left:'目标会话已离开',
    panel_unavailable:'原生面板不可用',location_unavailable:'地点已失效或站立空间不可用',failed:'游戏执行失败' };
const liveActions = { teleport_point:'传送到地图地点',teleport:'传送到玩家身边',kick:'踢出',broadcast:'广播',warning:'警告' };
function liveDraft(){
    return Boolean(live.selected || value('onlineBroadcastText') || el('onlinePenalty').open || el('onlineArchive').open);
}
function preferAvailable(servers){
    const list=servers.filter(s=>s.game_kind==='classified');
    list.sort((a,b)=>Number(!!b.plugin_online)-Number(!!a.plugin_online)||Number(!!b.online)-Number(!!a.online));
    const old=value('onlineServer'),selected=list.find(s=>s.id===old);
    const keep=selected&&(selected.plugin_online||liveDraft()||live.pinned===old);
    options('onlineServer',list.map(s=>[s.id,s.name+(s.plugin_online?'':s.online?' · 游戏未就绪':' · 离线')]));
    if(!keep&&list.length)el('onlineServer').value=list[0].id;
    if(old!==value('onlineServer')){
        if(old){live.selected=null;live.players=[];live.locations=[];live.boot=null;cancelOnline();}
        el('onlineBroadcast').reset();
    }
    if(!list.length)el('onlineBroadcast').hidden=true;
}
async function availableOnFailure(server,view){
    if(live.pinned===server||liveDraft()||Date.now()<(live.probeAfter||0))return;
    live.probeAfter=Date.now()+10000;
    const current=await call('admin/overview');
    if(view!==state.view||state.active!=='online'||server!==value('onlineServer')||liveDraft()||live.pinned===server)return;
    const ids=new Set(view.servers.map(s=>s.id));
    const rows=current.servers.filter(s=>ids.has(s.id));
    if(rows.some(s=>s.id!==server&&s.plugin_online&&s.game_kind==='classified')){
        preferAvailable(rows.map(s=>s.id===server?{...s,plugin_online:false}:s));
    }
}
function renderPlayers(){
    if(el('onlineArchive').open)return;
    const focusedUid=document.activeElement?.dataset?.archiveUid;
    const needle=value('onlineSearch').normalize('NFKC').trim().toLowerCase();
    const uidQuery=needle.match(/^uid\s*[:#]?\s*(\d+)$/)?.[1];
    const terms=needle.split(/\s+/).filter(Boolean);
    const players=live.players.filter(player=>{
        const uid=playerUid(player.Identity);
        if(uidQuery)return uid===uidQuery;
        const name=(player.Name||'').normalize('NFKC').toLowerCase();
        const room=(player.Location||'').normalize('NFKC').toLowerCase();
        return terms.every(term=>uid.includes(term)||name.includes(term)||room.includes(term));
    });
    tableAt('onlineRows',['昵称与 UID','当前位置','操作'],players.map(player=>{
        const uid=playerUid(player.Identity);
        const controls=[];
        if(nativeAllowed(player)){
            if(player.Protected)controls.push(textNode('span','原生管理员 · 已授权操作','tag'));
            const control=(label,mode)=>operationButton(label,()=>{
                live.selected=player.Session;
                el('onlineMessage').value='';
                el('mapTarget').value='';
                el('referenceTarget').value='';
                options('onlineKind',[...(has('live.teleport')?[['teleport_point','传送到地图地点'],['teleport','传送到在线玩家身边']]:[]),
                    ...(has('live.kick')?[['kick','移出服务器']]:[])]);
                el('onlineKind').value=mode;
                updateOnlineAction();
                el('onlineAction').scrollIntoView({block:'nearest'});
            });
            if(has('live.teleport'))controls.push(control('传送',live.locations.length?'teleport_point':'teleport'));
            if(has('live.kick'))controls.push(control('踢出','kick'));
            if(has('warning.issue'))controls.push(operationButton('警告',()=>openOnlinePenalty(uid,'warning')));
            if(has('ban.issue'))controls.push(operationButton('封禁',()=>openOnlinePenalty(uid,'ban')));
            if(state.view.workspace?.owns){
                const title=textNode('button','设置称号');
                title.onclick=async()=>{
                    const server=value('onlineServer');
                    showScreen('titles');
                    el('headServer').value=server;
                    try{
                        await loadHeads();
                        if(state.active==='titles'&&heads.server===server){
                            el('headMode').value='personal';
                            el('headUid').value=uid;
                            renderHead();
                        }
                    }catch(error){set('status',error.message);}
                };
                controls.push(title);
            }
        }else controls.push(textNode('span','原生管理员保护','tag'));
        if(state.view.reviewer||has('penalty.read')){
            const archive=textNode('button','全局档案');
            archive.dataset.archiveUid=uid;
            archive.onclick=()=>openPlayerArchive(uid,archive,{server:value('onlineServer'),game:'classified',nickname:player.Name});
            controls.push(archive);
        }
        return [playerLabel(uid,player.Name),player.Location||'未上报',controls];
    }),needle?'没有匹配的在线玩家':'当前没有在线玩家');
    if(focusedUid)Array.from(el('onlineRows').querySelectorAll('[data-archive-uid]')).find(item=>item.dataset.archiveUid===focusedUid)?.focus({preventScroll:true});
}
let onlinePenalty;
const onlineTime=StationDuration.mount(el('onlineDuration'));
function onlinePenaltyError(message){
    set('onlinePenaltyError',message);
    el('onlinePenaltyError').hidden=!message;
}
async function openOnlinePenalty(uid,kind){
    const server=value('onlineServer');
    const matches=live.players.filter(p=>playerUid(p.Identity)===uid);
    if(matches.length!==1||!live.boot||!nativeAllowed(matches[0])){set('status','玩家会话已变化或不可操作，请刷新名单。');return;}
    const draft={uid,kind,server,boot:live.boot,session:matches[0].Session,templates:[]};
    onlinePenalty=draft;
    const label=kind==='ban'?'封禁':'警告';
    set('onlinePenaltyTitle',label+'玩家');
    set('onlinePenaltyTarget',playerLabel(uid,live.players.find(p=>playerUid(p.Identity)===uid)?.Name)+' · '+state.view.servers.find(row=>row.id===server)?.name);
    set('sendOnlinePenalty','确认'+label);
    el('sendOnlinePenalty').classList.toggle('danger',kind==='ban');
    el('onlinePenaltyForm').reset();
    loadBanScope('onlineBanScope',server,kind==='ban');
    onlineTime.reset();
    serverApi(server,'durations').then(rows=>{if(onlinePenalty===draft)onlineTime.shortcuts(rows[0]?.duration_presets);}).catch(()=>{});
    options('onlinePenaltyTemplate',[['','手动填写']]);
    onlinePenaltyError('');
    el('onlinePenalty').showModal();
    try{
        const rows=await serverApi(server,'templates');
        if(onlinePenalty!==draft)return;
        draft.templates=rows.filter(row=>row.kind==='both'||row.kind===kind);
        options('onlinePenaltyTemplate',[['','手动填写'],...draft.templates.map(row=>[row.id,(row.tag?row.tag+' · ':'')+row.body])]);
    }catch(error){if(onlinePenalty===draft)onlinePenaltyError('理由模板加载失败，可以直接填写理由。');}
}
el('cancelOnlinePenalty').onclick=StationFeedback.protectDraft(el('onlinePenalty'),el('closeOnlinePenalty'));
el('onlinePenalty').addEventListener('close',()=>{if(!el('onlinePenalty').open)onlinePenalty=null;});
el('onlinePenaltyTemplate').addEventListener('change',()=>{
    const template=onlinePenalty?.templates.find(row=>row.id===value('onlinePenaltyTemplate'));
    onlineTime.preset(template);
    if(template)el('onlinePenaltyReason').value=template.body;
});
el('onlinePenaltyForm').addEventListener('submit',async event=>{
    event.preventDefault();
    const draft=onlinePenalty,save=el('sendOnlinePenalty');
    if(!draft||save.disabled)return;
    save.disabled=true;
    onlinePenaltyError('');
    try{
        const duration=onlineTime.read();
        const template=draft.templates.find(row=>row.id===value('onlinePenaltyTemplate'));
        const scope=selectedBanScope('onlineBanScope',draft.server);
        const key=JSON.stringify([duration,value('onlinePenaltyReason'),template?.id,template?.version,scope]);
        if(draft.pending?.key!==key)draft.pending={key,id:crypto.randomUUID()};
        await serverApi(draft.server,'penalties',{requestId:draft.pending.id,player:draft.uid,kind:draft.kind,boot:draft.boot,session:draft.session,
            original:value('onlinePenaltyReason'),duration,templateId:template?.id,templateVersion:template?.version,...scope});
        if(onlinePenalty!==draft)return;
        el('onlinePenalty').close();
        set('status','处罚已登记，等待游戏节点同步。');
        await refreshOnline();
    }catch(error){if(onlinePenalty===draft)onlinePenaltyError(error.message);}
    finally{save.disabled=false;}
});
function updateOnlineAction(){
    const player=live.players.find(row=>row.Session===live.selected&&nativeAllowed(row));
    el('onlineAction').hidden=!player;
    if(!player)return;
    set('onlineTarget','玩家 '+playerLabel(player.Identity,player.Name));
    const mode=value('onlineKind');
    const references=live.players.filter(row=>nativeAllowed(row)&&row.Session!==player.Session);
    options('mapTarget',[['','选择地图地点'],...live.locations.map(point=>[point.Id,point.Name])]);
    options('referenceTarget',[['','选择在线玩家'],...references.map(row=>[row.Session,playerLabel(row.Identity,row.Name)+(row.Location?' · '+row.Location:'')])]);
    el('mapTargetField').hidden=mode!=='teleport_point';
    el('referenceTargetField').hidden=mode!=='teleport';
    el('onlineMessageField').hidden=mode!=='kick';
    el('onlineMessage').required=mode==='kick';
    const mapPoint=live.locations.find(point=>point.Id===value('mapTarget'));
    const reference=references.find(row=>row.Session===value('referenceTarget'));
    set('destinationHint',mode==='teleport_point'?(mapPoint?'目标地点 '+mapPoint.Name:live.locations.length?'从列表选择目标地点。':'本轮暂未上报可站立的地图地点。'):
        mode==='teleport'?(reference?'移动到 '+playerLabel(reference.Identity,reference.Name)+' 执行时所在的位置。':references.length?'从列表选择参照玩家。':'当前没有其他可选玩家。'):'游戏会把填写的提示展示给被移出的玩家。');
    el('sendOnline').disabled=mode==='teleport_point'&&!mapPoint||mode==='teleport'&&!reference;
    set('sendOnline',mode==='kick'?'确认踢出':'确认传送');
}
function cancelOnline(){
    live.selected=null;
    el('onlineAction').hidden=true;
}
function renderLiveGameState(snapshot,commands=[]){
    const supported=serverGame(value('onlineServer'))==='classified';
    el('onlineGameStatePanel').hidden=!supported;
    if(!supported)return;
    const observed=snapshot?.current&&snapshot.game_state?JSON.parse(snapshot.game_state):{};
    set('onlineGameStateSummary','游戏状态 · 仅查看'+(snapshot?.plugin_version?' · 插件 '+snapshot.plugin_version:'')+
        (!snapshot?.current?' · 等待最新游戏回执':Object.keys(observed).length?'':' · 当前插件未上报状态'));
    metrics('onlineGameState',['round','warhead','decontamination','power'].map(key=>[gameEventNames[key],gameStateLabel(key,observed[key]||'unavailable')]));
    const version=snapshot?.current?snapshot.plugin_version:null;
    const tested=version==='0.9.4',runtime=['0.9.5','0.9.6','0.9.7'].includes(version);
    set('capabilityVersion',!snapshot?.current?'等待游戏心跳，暂时无法确认本服能力。':
        '本服插件 '+(version||'版本未知')+(runtime?' · 已验证本地专服启动、状态和广播回执。':tested?' · 验证环境为本地专服与原版客户端。':' · 此版本未纳入本轮实测。'));
    const capabilities=[
        ['kick','已验证离服'],['broadcast','已验证调用'],['warning','已验证调用'],
        ['teleport_point','已验证调用，落点待核实'],['teleport','待双人验证']
    ].map(([kind,result])=>{
        const last=snapshot?.current&&commands.find(row=>row.boot===snapshot.boot&&row.kind===kind);
        return [liveActions[kind],tested?result:runtime?(kind==='broadcast'?'已验证调用':'待客户端复测'):'版本未核实',last?
            (liveStates[last.status]||last.status)+' · '+timeLabel(last.created):snapshot?.current?'暂无回执':'等待心跳'];
    });
    const count=Object.values(observed).filter(value=>value&&value!=='unavailable').length;
    capabilities.push(['回合、核弹头、净化、供电','仅查看',count?'已上报 '+count+' 项':'暂无状态'],
        ['物品发放、切换角色、禁言','网页未接入','—'],['满服预留位','待满服验证','—']);
    tableAt('capabilityRows',['功能','验证情况','本服最近一次指令或状态'],capabilities);
    return observed.round;
}
async function refreshOnline(){
    const server=value('onlineServer');
    if(!server||live.polling)return;
    const view=state.view;
    const classified=serverGame(server)==='classified';
    el('voiceShortcut').hidden=!classified||!canOpen('market');
    el('onlineBroadcast').hidden=!has('live.broadcast')||!classified;
    if(!classified){
        renderLiveGameState();
        live.players=[];live.locations=[];cancelOnline();renderPlayers();
        set('onlineState','此游戏适配器尚未提供在线管理回执。');
        el('onlineCommands').replaceChildren();
        return;
    }
    live.polling=true;
    try{
        const data=await api('/api/servers/'+encodeURIComponent(server)+'/live');
        if(state.active!=='online'||state.view!==view||value('onlineServer')!==server)return;
        live.boot=data.snapshot?.current?data.snapshot.boot:null;
        live.players=data.snapshot?.current?JSON.parse(data.snapshot.roster):[];
        live.locations=data.snapshot?.current?JSON.parse(data.snapshot.locations||'[]'):[];
        const round=renderLiveGameState(data.snapshot,data.commands);
        set('onlineState',round==='unavailable'?startupHelp:data.snapshot?.current?live.players.length+' 人在线 · '+live.locations.length+' 个可用地图地点 · 回执 '+new Date(data.snapshot.seen).toLocaleTimeString('zh-CN'):'暂无近期游戏回执');
        renderPlayers();
        updateOnlineAction();
        el('onlineBroadcast').querySelector('button').disabled=!live.boot;
        if(!live.boot){
            if(liveDraft())set('onlineState','当前服不可用，已保留当前目标。请确认后手动切换。');
            else await availableOnFailure(server,view);
        }
        tableAt('onlineCommands',['下发时间','操作','目标','目的地','状态'],data.commands.map(command=>[
            timeLabel(command.created),liveActions[command.kind]||command.kind,playerLabel(command.target,command.nickname)||'全服',
            command.kind==='teleport'?(command.destination_label?.endsWith('@classified')?playerLabel(command.destination_label,command.destination_name):'在线玩家'):command.destination_label||'—',
            command.kind==='warning'&&command.status==='invoked'?'游戏已调用警告 · 无客户端显示回执':liveStates[command.status]||command.status
        ]),'暂无游戏指令');
    }catch(error){
        if(state.active==='online'&&state.view===view&&value('onlineServer')===server){
            renderLiveGameState();
            el('onlineCommands').replaceChildren();
            live.players=[];live.locations=[];cancelOnline();renderPlayers();
            set('onlineState','游戏列表同步失败。');live.boot=null;
            el('onlineBroadcast').querySelector('button').disabled=true;
            if(!liveDraft())await availableOnFailure(server,view).catch(()=>{});
        }
        throw error;
    }finally{
        live.polling=false;
        if(state.active==='online'&&(state.view!==view||value('onlineServer')!==server))refreshOnline().catch(error=>set('status',error.message));
    }
}
action('onlineRefresh',refreshOnline);
action('onlineBroadcast',async()=>{
    if(!live.boot)throw Error('当前游戏不可用，请选择在线服');
    await serverApi(value('onlineServer'),'live',{kind:'broadcast',message:value('onlineBroadcastText'),requestId:crypto.randomUUID()});
    el('onlineBroadcast').reset();
    await refreshOnline();
    set('status','广播已排队，请查看回执。');
},true);
action('cancelOnline',cancelOnline);
for(const id of ['onlineKind','mapTarget','referenceTarget'])el(id).addEventListener('change',updateOnlineAction);
el('onlineSearch').addEventListener('input',renderPlayers);
el('onlineServer').addEventListener('change',()=>{
    live.pinned=value('onlineServer');live.boot=null;el('onlineBroadcast').reset();
    el('onlineCommands').replaceChildren();
    renderLiveGameState();
    live.players=[];live.locations=[];cancelOnline();renderPlayers();
    set('onlineState','正在加载游戏名单…');
    refreshOnline().catch(error=>set('status',error.message));
});
let pendingLive;
action('onlineAction',async()=>{
    const server=value('onlineServer'),kind=value('onlineKind');
    const data={kind,session:live.selected};
    if(kind==='teleport_point')data.point=value('mapTarget');
    else if(kind==='teleport')data.destination=value('referenceTarget');
    else data.message=value('onlineMessage');
    const key=server+JSON.stringify(data);
    if(pendingLive?.key!==key)pendingLive={key,id:crypto.randomUUID()};
    await api('/api/servers/'+encodeURIComponent(server)+'/live',{...data,requestId:pendingLive.id});
    pendingLive=null;
    cancelOnline();
    await refreshOnline();
    set('status','指令已发送，请查看游戏指令回执。');
},true);
setInterval(()=>{
    if(state.active==='online'&&!el('console').hidden&&!document.hidden)refreshOnline().catch(error=>set('status',error.message));
},4500);
