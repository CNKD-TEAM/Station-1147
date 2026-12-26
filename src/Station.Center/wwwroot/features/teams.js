// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
function checks(id,choices,selected){
    el(id).replaceChildren(...choices.map(([key,name])=>{
        const label=document.createElement('label');
        const box=document.createElement('input');
        box.type='checkbox';box.value=key;box.checked=selected.includes(key);
        label.append(box,name);
        return label;
    }));
}
const checked=id=>Array.from(el(id).querySelectorAll('input:checked'),node=>node.value);
function showTeamTab(tab){
    el('teamMembers').hidden=tab!=='members';
    el('groupForm').hidden=tab!=='roles';
    for(const button of el('teamTabs').children)button.setAttribute('aria-pressed',String(button.dataset.team===tab));
}
for(const button of el('teamTabs').children)button.onclick=()=>showTeamTab(button.dataset.team);
showTeamTab('members');
const rightGroups={
    live:'在线指令',penalty:'处罚与档案',warning:'警告',ban:'封禁与合作组',audit:'审计与日志',rule:'自动处置',template:'处罚模板',appeal:'申诉工单',proposal:'全局封禁提案',member:'成员管理',native:'游戏原生权限'
};
function groupRights(){
    const blocks=new Map();
    const host=el('groupPermissions');
    for(const label of [...host.children]){
        const code=label.querySelector('input').value.split('.')[0];
        const name=rightGroups[code]||'其他授权';
        if(!blocks.has(name)){
            const group=document.createElement('section');
            group.append(textNode('strong',name));
            blocks.set(name,group);
        }
        blocks.get(name).append(label);
    }
    host.replaceChildren(...blocks.values());
    el('rightsSearch').value='';
    filterRights();
}
function filterRights(){
    const key=value('rightsSearch').toLowerCase();
    const host=el('groupPermissions');
    for(const block of host.children){
        for(const label of block.querySelectorAll('label')){
            label.hidden=!(block.firstChild.textContent+label.textContent+label.querySelector('input').value).toLowerCase().includes(key);
        }
        block.hidden=!block.querySelector('label:not([hidden])');
    }
    set('rightsCount','已选 '+checked('groupPermissions').length+' / '+host.querySelectorAll('input').length+' 项权限');
}
el('rightsSearch').oninput=filterRights;
el('groupPermissions').onchange=filterRights;
el('rightsSearch').onkeydown=event=>{if(event.key==='Enter')event.preventDefault();};
function loadGroup(){
    const group=state.view.groups.find(group=>group.id===value('group'));
    el('groupName').value=group?.name||'';
    el('groupPriority').value=group?.priority??20;
    el('deleteGroup').disabled=!group;
    checks('groupServers',state.view.servers.map(server=>[server.id,server.name]),group?.servers||[]);
    const groups=new Map();
    for(const server of state.view.servers.filter(s=>s.sync_group)){
        if(!groups.has(server.sync_group))groups.set(server.sync_group,[]);
        groups.get(server.sync_group).push(server.name+(server.sync_enabled?'':'（暂停）'));
    }
    checks('groupSyncGroups',Array.from(groups,([id,names])=>[id,names.join('、')]),group?.sync_groups||[]);
    if(!groups.size)set('groupSyncGroups','暂无合作组，可在「逻辑服管理 → 合作同步」邀请其他服。');
    checks('groupPermissions',state.view.available.map(key=>[key,permissionLabels[key]||key]),
        (group?.permissions||[]).flatMap(key=>legacyPermissions[key]||[key]));
    groupRights();
}
el('group').addEventListener('change',loadGroup);
let selectedMember=null;
function memberTable(){
    const needle=value('memberSearch').toLowerCase();
    const rows=state.view.members.filter(row=>!needle||(row.email+' '+row.group_name).toLowerCase().includes(needle));
    tableAt('memberRows',['邮箱','权限组','状态','操作'],rows.map(member=>{
        const revoke=textNode('button','收回权限','danger');
        revoke.onclick=async()=>{
            if(!await StationFeedback.decide('收回权限','收回后，该成员将失去此空间的访问权限。'))return;
            revoke.disabled=true;
            try{await call('admin/member',{action:'revoke',email:member.email});await reload();}
            catch(error){set('status',error.message);revoke.disabled=false;}
        };
        const details=operationButton('查看权限',()=>{selectedMember=member.email;renderMemberDetails(true);});
        return [member.email,member.group_name,member.disabled?'账号已停用':member.registered?'已注册':'等待注册',[details,revoke]];
    }),needle?'没有匹配的管理成员。':'还没有成员。');
    renderMemberDetails();
}
function renderMemberDetails(scroll=false){
    const member=state.view.members.find(row=>row.email===selectedMember);
    const group=member&&state.view.groups.find(row=>row.id===member.group_id);
    el('memberDetails').hidden=!group;
    if(!group)return;
    set('memberDetailsTitle',member.email+' · 权限');
    const grants=(group.permissions||[]).flatMap(key=>legacyPermissions[key]||[key]);
    const servers=state.view.servers.filter(server=>group.effective_servers?group.effective_servers.includes(server.id):
        group.servers.includes(server.id)||(server.sync_enabled&&group.sync_groups?.includes(server.sync_group)));
    describeList('memberAccess',[
        ['权限组',group.name],['账号状态',member.disabled?'已停用':member.registered?'已注册':'等待注册'],
        ['授权逻辑服',servers.map(server=>server.name).join('、')||'尚未授权逻辑服'],
        ['允许操作',grants.map(key=>permissionLabels[key]||key).join('、')||'尚未授权操作']
    ]);
    if(scroll)el('memberDetails').scrollIntoView({block:'nearest'});
}
el('memberSearch').addEventListener('input',memberTable);
action('memberEdit',()=>{
    const member=state.view.members.find(row=>row.email===selectedMember);
    if(!member)return;
    el('memberEmail').value=member.email;
    el('memberGroup').value=member.group_id;
    el('memberGroup').focus();
});
action('memberCopy',async()=>{await navigator.clipboard.writeText(value('shareLink'));StationFeedback.toast('成员入口已复制');});
action('createSpace',async()=>{await call('admin/create',{name:value('spaceName')});await reload();await loadHome();},true);
for(const [button,input] of [['copyLink','shareLink'],['copyCode','shareCode']])
    action(button,async()=>{await navigator.clipboard.writeText(value(input));StationFeedback.toast('已复制');});
action('groupForm',async()=>{
    const id=value('group');
    await call('admin/group',{id,action:id?'update':'create',name:value('groupName'),priority:el('groupPriority').valueAsNumber,servers:checked('groupServers'),syncGroups:checked('groupSyncGroups'),permissions:checked('groupPermissions')});
    await reload();
    set('status','权限组已保存');
},true);
action('deleteGroup',async()=>{
    if(!await StationFeedback.decide('删除权限组','删除后将无法再为成员分配该组权限。'))return;
    await call('admin/group',{id:value('group'),action:'delete'});
    await reload();
});
action('memberForm',async()=>{
    await call('admin/member',{action:'assign',group:value('memberGroup'),email:value('memberEmail')});
    el('memberEmail').value='';
    await reload();
    set('status','成员权限已保存');
},true);
