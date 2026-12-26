// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
function plannedStop(server){return !!server.confirmed_stopped;}
function nodeStatus(server){return !server.last_poll?'awaiting':!server.node_online?'offline':plannedStop(server)?'stopped':!server.game_online?'plugin':server.round_state==='unavailable'?'starting':'online';}
function diagnoseServer(id){
    diagnosticId=id;
    el('platformSearch').value=id;
    el('platformGame').value='';
    el('platformStatus').value='';
    openScreen('platform',true);
}
let platformServers=[];
let diagnosticId=null;
function describeList(id, entries){
    el(id).replaceChildren(...entries.map(([label,description])=>{
        const item=document.createElement('div');
        item.append(textNode('dt',label),textNode('dd',description??'—'));
        return item;
    }));
}
function renderPlatform(){
    const key=value('platformSearch').toLowerCase();
    const game=value('platformGame');
    const status=value('platformStatus');
    const rows=platformServers.filter(server=>(!game||game===server.game_kind)&&(!status||status===nodeStatus(server))&&
        (!key||server.name.toLowerCase().includes(key)||server.id.includes(key)));
    tableAt('platformRows',['逻辑服','连接状态','最近节点心跳','插件版本','诊断'],rows.map(server=>{
        const button=textNode('button','查看诊断');
        button.onclick=()=>{diagnosticId=server.id;showDiagnostic(server);};
        return [[textNode('strong',server.name),textNode('small',server.id)],
            textNode('span',nodeLabels[nodeStatus(server)],nodeStatus(server)==='online'?'tag online':'tag'),
            timeLabel(server.last_poll),server.plugin_version||'—',button];
    }),'没有匹配的逻辑服。');
    showDiagnostic(rows.find(server=>server.id===diagnosticId));
}
function showDiagnostic(server){
    el('platformDetail').hidden=!server;
    if(!server)return;
    set('platformDetailName',server.name+' · 节点诊断');
    describeList('platformDiagnostics',[
        ['ServerId',server.id],['连接状态',nodeLabels[nodeStatus(server)]],['最近节点心跳',timeLabel(server.last_poll)],
        ['所属主机',server.host_name||'未分配'],['NodeId',server.node_id],
        ['最近插件心跳',timeLabel(server.plugin_seen)],['最近策略确认',timeLabel(server.acknowledged_at)],
        ['插件版本',server.plugin_version],['守护归属',server.process_owner==='platform'?'云平台':server.process_owner==='managed'?'站点节点':'未上报'],
        ['进程状态',server.process_status],['进程状态更新时间',timeLabel(server.process_reported_at)],['插件上报丢弃事件',server.events_dropped]
    ]);
}
async function loadPlatform(){
    const data=await api('/api/platform/overview');
    if(state.active!=='platform')return;
    platformServers=data.servers;
    metrics('platformSummary',Object.entries(nodeLabels).map(([key,label])=>[label,platformServers.filter(server=>nodeStatus(server)===key).length]));
    renderPlatform();
}
for(const id of ['platformSearch','platformGame','platformStatus'])el(id).addEventListener('input',renderPlatform);
action('copyPlatformId',async()=>{if(diagnosticId){await navigator.clipboard.writeText(diagnosticId);StationFeedback.toast('已复制 ServerId');}});

const workspaceDirectory={page:0,request:0,detailRequest:0,detail:null};
const ownerStates={active:'可管理',disabled:'账号已停用',not_authorized:'无服主权限'};
async function loadWorkspaces(page=workspaceDirectory.page,clearDetail=false){
    const run=++workspaceDirectory.request;
    const filters=new URLSearchParams({q:value('workspaceQuery'),status:value('workspaceState'),page});
    const data=await api('/api/platform/workspaces?'+filters);
    if(state.active!=='workspaces'||run!==workspaceDirectory.request)return;
    workspaceDirectory.page=data.page;
    set('workspacePageLabel','第 '+(data.page+1)+' 页');
    el('workspacePrevious').disabled=data.page===0;
    el('workspaceNext').disabled=!data.hasMore;
    tableAt('workspaceRows',['空间','服主','账号状态','节点在线 / 逻辑服','成员','操作'],data.workspaces.map(row=>[
        [textNode('strong',row.name),textNode('small',row.id)],
        [textNode('strong',row.owner_name),textNode('small',row.owner_email||'—')],
        textNode('span',ownerStates[row.owner_state],row.owner_state==='active'?'tag online':'tag account-disabled'),
        row.connected+' / '+row.instances,row.members,operationButton('查看空间',()=>openWorkspaceDetail(row.id,true))
    ]),'没有符合条件的服主空间。');
    if(clearDetail){
        workspaceDirectory.detail=null;
        workspaceDirectory.detailRequest++;
        el('workspaceDetail').hidden=true;
    }else if(workspaceDirectory.detail)await openWorkspaceDetail(workspaceDirectory.detail.owner.id);
}
async function openWorkspaceDetail(id,scroll=false){
    const run=++workspaceDirectory.detailRequest;
    const data=await api('/api/platform/workspaces/'+id);
    if(state.active!=='workspaces'||run!==workspaceDirectory.detailRequest)return;
    workspaceDirectory.detail=data;
    set('workspaceDetailName',data.owner.name);
    el('workspaceInvite').onclick=()=>openStaffDialog('',id).catch(e=>set('status',e.message));
    describeList('workspaceFacts',[
        ['空间 ID',id],['服主',data.owner.owner_name],['邮箱',data.owner.owner_email],['状态',ownerStates[data.owner.owner_state]],
        ['逻辑服',data.servers.length],['主机',data.counts.hosts],['管理成员',data.counts.members],['权限组',data.counts.roles]
    ]);
    tableAt('workspaceServers',['逻辑服','节点 / 插件状态','最近节点心跳','操作'],data.servers.map(server=>[
        [textNode('strong',server.name),textNode('small',server.id)],nodeLabels[nodeStatus(server)],timeLabel(server.last_poll),
        operationButton('查看节点',()=>diagnoseServer(server.id))
    ]),'该空间尚未登记逻辑服。');
    el('workspaceDetail').hidden=false;
    if(scroll)el('workspaceDetail').scrollIntoView({block:'nearest'});
}
action('workspaceFilters',()=>loadWorkspaces(0,true),true);
action('workspacePrevious',()=>loadWorkspaces(workspaceDirectory.page-1,true));
action('workspaceNext',()=>loadWorkspaces(workspaceDirectory.page+1,true));
action('workspaceAccount',()=>{
    if(!workspaceDirectory.detail)return;
    el('accountSearch').value=workspaceDirectory.detail.owner.owner_id;
    el('accountRole').value=el('accountState').value='';
    accountList.page=0;
    openScreen('accounts',true);
});
action('workspaceAudit',()=>{
    const data=workspaceDirectory.detail;
    if(!data)return;
    auditWorkspace={id:data.owner.id,name:data.owner.name,servers:data.servers};
    for(const id of ['auditServer','auditOperation','auditActor','auditTarget','auditFrom','auditTo'])el(id).value='';
    openScreen('siteAudit',true);
});

