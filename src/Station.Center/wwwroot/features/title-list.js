// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
const titleListState={run:0,data:null,page:0,tab:'players'};
function selectTitleServer(server){
    if(value('titleListServer')!==server){clearTitleFilters();titleListState.tab='players';}
    el('titleListServer').value=server;
    openScreen('titleList',true);
}
function editListedTitle(server,mode='personal',key=''){
    el('headServer').value=server;
    heads.nextEdit={server,mode,key};
    openScreen('titles',true);
}
action('browseTitles',()=>selectTitleServer(value('headServer')));
action('newTitle',()=>editListedTitle(value('titleListServer'),titleListState.tab==='groups'?'group':'personal'));
el('titleListServer').onchange=()=>{clearTitleFilters();loadTitleList().catch(error=>set('status',error.message));};
async function loadTitleList(){
    const server=value('titleListServer');
    const run=++titleListState.run;
    titleListState.data=null;
    el('titleScope').replaceChildren();
    set('titleCount','');
    el('titlePager').hidden=true;
    el('titleSources').open=false;
    set('titleDelivery',server?'读取中…':'未选择逻辑服');
    set('titleSourceLabel','来源与同步范围');
    for(const [id,label] of [['titlePlayers','玩家称号'],['titleGroups','身份组'],['titleRemoved','可恢复']])set(id,label);
    set('titleRows',server?'正在读取头衔…':'请先选择逻辑服');
    el('newTitle').disabled=!server;
    if(!server)return;
    try{
        const data=await api('/api/servers/'+encodeURIComponent(server)+'/identity');
        if(run!==titleListState.run||state.active!=='titleList')return;
        titleListState.data=data;
        options('titleGroupFilter',[['','全部身份组'],...data.groups.map(g=>[g.id,g.name+' · '+g.number])]);
        const ack=data.delivery;
        set('titleDelivery',ack?.confirmed?'插件已确认':ack?.issued?'已下发，待插件确认':'等待节点拉取');
        el('titleDelivery').title=ack?.acknowledged_at?'最近回执 '+timeLabel(ack.acknowledged_at):'尚无回执';
        showTitleRows();
    }catch(error){
        if(run===titleListState.run){set('titleDelivery','读取失败');set('titleRows',error.message||'读取失败，请刷新重试。');}
        return;
    }
    await loadTitleSources(server,run).catch(()=>{
        if(run===titleListState.run){set('titleSourceLabel','同步范围读取失败，请重试');set('titleScope','无法核对来源。请点击检查同步。');}
    });
}
async function loadTitleSources(server,run){
    const {current,group,members,leader}=await selectedBranch(server);
    if(run!==titleListState.run||!current||value('titleListServer')!==server)return;
    const scope=el('titleScope');
    const active=group?.enabled&&leader&&group.features.includes('titles')&&members.length>1;
    set('titleSourceLabel',(active?current===leader?'主服 · 同步至 '+(members.length-1)+' 台分服':'分服 · 继承自 '+leader.name:'本服独立设置')+
        (titleListState.data.nativeConflicts?' · '+titleListState.data.nativeConflicts+' 个原生归属冲突':'')+' · 查看来源');
    titleListState.data.followers='';
    if(active){
        const followers=members.filter(s=>s!==leader);
        if(current===leader)titleListState.data.followers=followers.map(x=>x.name).join('、');
        scope.append(textNode('strong','头衔单向同步 · '+leader.name+' → '+followers.map(x=>x.name).join('、')));
        scope.append(textNode('p','分服已有的同 UID 设置优先保留。在分服添加头衔不会传回主服。'));
        if(!leader.identities&&(!leader.native_count||!group.features.includes('native'))){
            scope.append(textNode('p','主服目前没有可下发的身份。请在主服录入头衔，或由主服插件或守护上报 admins.ini。'));
        }
        const links=textNode('div','','row-actions');
        for(const s of members.filter(x=>x!==current))
            links.append(operationButton('查看'+s.name+'头衔',()=>selectTitleServer(s.id)));
        scope.append(links);
    }else if(group){
        scope.append(textNode('p',!group.enabled?'分服同步已暂停。':members.length<2?'分服组还没有其他服。':'此组未开启头衔同步。'));
    }
    if(!current.native_seen){
        scope.append(textNode('small','中心尚未收到本服 admins.ini，暂时无法预览原生头衔。'));
        return;
    }
    const native=titleListState.data.nativeTitles||[];
    const count=native.filter(n=>idArray(n.effective_title).some(part=>part.text?.trim())).length;
    const conflicts=Number(titleListState.data.nativeConflicts)||0;
    scope.append(textNode('small','本服 admins.ini · '+timeLabel(current.native_seen)+' · '+count+' 个非空头衔。修改和删除只影响头衔显示，原文件保留。'+
        (conflicts?conflicts+' 个 UID 归属多个组，已跳过。':'')));
    showTitleRows();
}
const quickEditor=new TitleEditor('quick');
let quickEntry=null,quickSaving=false;
function openQuickTitle(entry,action){
    if(quickSaving||value('titleListServer')!==entry.server||titleListState.run!==entry.run)return;
    const editing=action==='title.set',restore=action==='title.restore';
    const dialog=el('quickTitle');
    quickEntry={entry,action};
    const {name,mode,parts,original}=entry;
    const hide=mode!=='group'&&titleHasText(original);
    set('quickHeading',editing?'编辑称号':restore?'恢复来源称号':hide?'隐藏称号':'移除称号');
    set('quickTarget',el('titleListServer').selectedOptions[0].textContent+' · '+name);
    const impact=mode==='group'?'本服有 '+entry.usage.following+' 名成员跟随此组。个人设置不受影响。':
        mode==='inherited'?'仅修改本服这名玩家的显示，主服和其他分服不变。':
        (mode==='native'?'只修改该 UID 的显示，原始 admins.ini 保留。':'只修改这名玩家的头衔。');
    const sync=mode==='inherited'?'':entry.followers===undefined?' 同步范围未确认，请先核对分服设置。':entry.followers?' 同步范围包含 '+entry.followers+'，分服已有的本服设置优先。':'';
    set('quickImpact',impact+sync+' 不更改管理员权限。'+(restore?' 将重新跟随来源。':!editing?(hide?' 本服自定义配色将清除，恢复时使用来源称号。':' 移除后需重新填写。'):''));
    set('quickError','');
    const sample=restore?original:parts;
    quickEditor.load(sample);
    const old=el('quickOriginal');
    old.hidden=!editing||!parts.length;
    old.replaceChildren(textNode('span','当前'),titleSample(parts));
    set('quickLimit',quickEditor.glyphs.length+' / 48');
    el('quickColor').value=sample[0]?.color||'#33ffff';
    el('quickEnd').value=sample.at(-1)?.color||'#ffff00';
    el('quickFields').hidden=!editing;
    el('quickText').disabled=!editing;
    el('quickSubmit').className=editing||restore?'primary':'danger';
    set('quickSubmit',editing?'保存修改':restore?'确认恢复':hide?'确认隐藏':'确认移除');
    dialog.showModal();
    el(editing?'quickText':'quickCancel').focus();
}
el('quickCancel').onclick=()=>el('quickTitle').close();
el('quickTitle').oncancel=e=>{if(quickSaving)e.preventDefault();};
el('quickTitle').onclose=()=>{quickEntry=null;};
el('quickSolid').onclick=()=>quickEditor.paint([value('quickColor')]);
el('quickGradient').onclick=()=>quickEditor.paint([value('quickColor'),value('quickEnd')],true);
el('quickRainbow').onclick=()=>quickEditor.paint(rainbowColors);
el('quickForm').onsubmit=async e=>{
    e.preventDefault();
    if(quickSaving||!quickEntry)return;
    const {entry,action}=quickEntry;
    if(entry.run!==titleListState.run||value('titleListServer')!==entry.server||state.active!=='titleList'){
        set('quickError','当前列表已变化，请关闭后重新选择。');return;
    }
    const body={...entry.request,action,mode:entry.mode};
    if(action==='title.set'){
        quickEditor.update();
        body.title=quickEditor.parts();
        if(!value('quickText').trim()||quickEditor.glyphs.length>48){
            set('quickError','请填写 1 至 48 个可见字符。');return;
        }
    }
    quickSaving=el('quickSubmit').disabled=el('quickCancel').disabled=true;
    set('quickError','');
    try{
        await api('/api/servers/'+encodeURIComponent(entry.server)+'/identity',body);
        el('quickTitle').close();
        if(state.active==='titleList'&&value('titleListServer')===entry.server){
            await loadTitleList();
            set('status',(action==='title.remove'?'头衔已移除':action==='title.restore'?'已恢复来源头衔':'头衔已保存')+'，等待游戏服同步。');
        }
    }catch(error){set('quickError',error.message);}
    finally{quickSaving=el('quickSubmit').disabled=el('quickCancel').disabled=false;}
};

// Keep player assignments separate from group definitions. Only render the visible page.
const titlePageSize=20;
const titleHasText=parts=>parts.some(p=>p.text?.trim());
function titleSample(parts){
    const badge=textNode('span','','title-sample');
    for(const piece of parts){
        const span=textNode('span',piece.text);
        if(piece.color)span.style.color=piece.color;
        badge.append(span);
    }
    return badge;
}
function titleRecords(data){
    const players=[],removed=[],groups=[],members=[],usage=new Map();
    const server=value('titleListServer'),run=titleListState.run;
    function record(item,mode,source,base,changed){
        const group=mode==='group',personal=mode==='personal';
        const original=idArray(base),parts=idArray(group?item.title:item.effective_title);
        const empty=!titleHasText(parts),canRestore=changed&&titleHasText(original);
        const name=group?item.name:playerLabel(item.uid,item.nickname);
        const request=group?{groupId:item.id,revision:item.revision}:personal?
            {uid:item.uid,revision:item.revision}:{uid:item.uid,check:item.check};
        const origin=personal?(titleHasText(idArray(item.custom_title))?'custom':item.group_id?'assigned':'unassigned'):mode;
        const entry={item,name,mode,source,origin,server,run,original,parts,request,changed,empty,canRestore,
            get followers(){return data.followers},
            search:[name,source,item.group_name,item.group_number,item.number,item.title_number,
                ...[parts,original].map(list=>list.map(p=>p.text).join(''))].join(' ').toLowerCase()};
        if(group){
            entry.usage=usage.get(item.id)||{members:0,following:0};
            groups.push(entry);
        }else{
            if(personal&&item.group_id){
                members.push(entry);
                const counts=usage.get(item.group_id)||{members:0,following:0};
                counts.members++;
                if(!item.hide_group_title&&origin==='assigned')counts.following++;
                usage.set(item.group_id,counts);
            }
            if(!empty)players.push(entry);
            if(empty&&canRestore)removed.push(entry);
        }
    }
    for(const m of data.members){
        const own=titleHasText(idArray(m.custom_title));
        record(m,'personal',own?'个人设置':m.hide_group_title?'已隐藏组称号':m.group_id?'跟随身份组':'未设置',m.group_title,own||m.hide_group_title);
    }
    for(const m of data.nativeTitles||[])record(m,'native','本服游戏配置',m.original_title,m.changed);
    for(const m of data.inherited||[])if(m.titles_enabled!==false)record(m,'inherited','主服继承',m.original_title,m.changed);
    for(const g of data.groups)record(g,'group','身份组',null,false);
    return {players,groups,removed,members};
}
function titleRow(entry){
    const {mode,item,name,source,original,empty,parts,canRestore,changed,usage}=entry;
    const group=mode==='group';
    const who=textNode('div','','title-who');
    who.append(textNode('strong',name));
    if(group)who.append(textNode('small','组 ID '+item.number));
    else if(item.suspended)who.append(textNode('small','账号授权已暂停'));
    const preview=textNode('div','','title-preview');
    if(empty&&!canRestore)preview.append(textNode('span','未设称号','title-muted'));
    else if(empty&&titleListState.tab!=='removed')preview.append(textNode('span','已隐藏','title-muted'));
    else preview.append(titleSample(empty?original:parts));
    if(!empty&&canRestore)preview.append(textNode('small','原称号 · '+original.map(p=>p.text).join('')));
    const info=textNode('div','','title-source');
    if(group){
        info.append(textNode('span',usage.members+' 名成员'),textNode('small',usage.following+' 人跟随组设置'));
    }else{
        info.append(textNode('span',source));
        const detail=[mode==='inherited'?item.source:mode==='native'?'admins.ini · 组 '+item.number:'',item.group_name,
            changed&&mode!=='personal'&&!empty?'本服已覆盖':''].filter(Boolean);
        if(detail.length)info.append(textNode('small',detail.join(' · ')));
    }
    const buttons=textNode('div','','row-actions');
    function add(label,handler,kind){
        const b=operationButton(label,handler);
        b.className=kind||'';
        b.setAttribute('aria-label',label+' · '+name);
        buttons.append(b);
    }
    if(!empty||group||(!canRestore&&mode==='personal'))add(empty?'设置称号':'修改',()=>openQuickTitle(entry,'title.set'),'title-edit');
    if(!empty)add(!group&&titleHasText(original)?'隐藏':'移除',
        ()=>openQuickTitle(entry,'title.remove'),'title-remove');
    if(canRestore)add(empty?'恢复显示':'恢复来源',()=>openQuickTitle(entry,'title.restore'));
    if((mode==='personal'&&titleListState.tab!=='removed')||group)add(group?'组设置':'身份设置',()=>editListedTitle(entry.server,mode,group?item.id:item.uid));
    if(group&&usage.members)add('查看成员',()=>{
        titleListState.tab='players';
        clearTitleFilters();
        el('titleGroupFilter').value=item.id;
        showTitleRows();
    });
    return [who,preview,info,buttons];
}
function clearTitleFilters(){
    el('titleFilter').value=el('titleOrigin').value=el('titleGroupFilter').value='';
    titleListState.page=0;
}
function selectTitleTab(tab){
    titleListState.tab=tab;
    clearTitleFilters();
    showTitleRows();
}
function showTitleRows(){
    const data=titleListState.data;
    if(!data)return;
    const tab=titleListState.tab||'players',group=tab==='groups',removed=tab==='removed';
    const lists=titleRecords(data);
    for(const [key,id,label] of [['players','titlePlayers','玩家称号'],['groups','titleGroups','身份组'],['removed','titleRemoved','可恢复']]){
        el(id).setAttribute('aria-pressed',String(tab===key));
        set(id,label+' '+lists[key].length);
    }
    el('titleOrigin').hidden=group;
    el('titleGroupFilter').hidden=group||!data.groups.length;
    el('titleFilter').placeholder=group?'搜索组名、组 ID 或称号':'搜索昵称、UID、称号或身份组';
    set('newTitle',group?'新建身份组':'添加玩家称号');
    const origin=group?'':value('titleOrigin'),groupId=group?'':value('titleGroupFilter');
    const query=value('titleFilter').trim().toLowerCase().split(/\s+/).filter(Boolean);
    const entries=!removed&&groupId?lists.members:lists[tab];
    const rows=entries.filter(entry=>(!origin||entry.origin===origin)&&(!groupId||entry.item.group_id===groupId)
        &&query.every(word=>entry.search.includes(word)));
    const pages=Math.ceil(rows.length/titlePageSize);
    const page=titleListState.page=Math.max(0,Math.min(titleListState.page||0,pages-1));
    const visible=rows.slice(page*titlePageSize,(page+1)*titlePageSize);
    const filtered=origin||groupId||query.length;
    const hint=group?'组称号仅影响跟随该组的玩家。':removed?'恢复后将重新跟随当前来源。':groupId?'含未设称号和已隐藏的组成员。':'仅列出已设置的称号。个人设置优先。';
    set('titleCount',(filtered?'匹配 ':'共 ')+rows.length+(group?' 组':' 人')+' · '+hint);
    tableAt('titleRows',[group?'身份组':'玩家',removed?'可恢复称号':'称号预览',group?'本服使用情况':'来源','操作'],
        visible.map(titleRow),filtered?'没有匹配结果，请重置筛选条件。':group?'暂无身份组。创建后可为多名玩家统一设置称号。':
            removed?'没有可以恢复的来源称号。':'暂无已设置称号的玩家。可添加个人称号或配置身份组。');
    el('titlePager').hidden=pages<=1;
    el('titlePrev').disabled=page<=0;
    el('titleNext').disabled=page>=pages-1;
    set('titlePage',(page+1)+' / '+Math.max(1,pages));
}
el('titlePlayers').onclick=()=>selectTitleTab('players');
el('titleGroups').onclick=()=>selectTitleTab('groups');
el('titleRemoved').onclick=()=>{
    titleListState.tab=titleListState.tab==='removed'?'players':'removed';
    titleListState.page=0;
    showTitleRows();
};
el('titleClear').onclick=()=>{clearTitleFilters();showTitleRows();};
el('titleOrigin').onchange=el('titleGroupFilter').onchange=el('titleFilter').oninput=()=>{
    titleListState.page=0;showTitleRows();
};
for(const [id,step] of [['titlePrev',-1],['titleNext',1]])el(id).onclick=()=>{
    titleListState.page+=step;
    showTitleRows();
    el('titleCount').scrollIntoView({block:'center'});
};
action('titleCheck',loadTitleList);
el('quickText').addEventListener('input',()=>set('quickLimit',quickEditor.glyphs.length+' / 48'));
