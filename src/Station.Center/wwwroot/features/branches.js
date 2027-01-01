// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
const branchOptions=[
    ['admins','游戏管理员与权限','从主服继承身份组权限和预留位。绑定账号需在分服有对应授权。'],
    ['native','读取主服 admins.ini','使用守护上报的有效管理员，忽略密码。只下发游戏策略，不覆盖分服文件。'],
    ['titles','游戏头衔','同步主服的个人头衔和身份组头衔。分服已有同 UID 配置优先。'],
    ['web','管理台成员权限','主服已授权的权限组自动获得各分服相同权限。独立授权保留。'],
    ['bans','封禁与解封（双向）','主服、分服新增的手动封禁互相同步。任一服可解除组内的同批封禁。'],
    ['native_bans','游戏内封禁同步','信任组内各服上报的新原生封禁，全组执行。插件 0.9.19 起支持同步解封。单次踢出不联动。'],
    ['warnings','玩家警告','各服收到新警告并按自己的自动处置设置计数。'],
    ['rules','警告规则','合并各服规则，同一规则采用最新版本。自动处置开关各自保留。'],
    ['templates','处罚模板与常用时长','合并模板，初始常用时长采用主服设置，之后各服的修改互相同步。'],
    ['hours','管理在线时长','合并各服榜单，按 UID 统计，在线时间重叠部分只计一次。']
];
const branchDesk={servers:[],groups:[],run:0,edit:null,preview:null};
const branchCall=data=>call('admin/branches',data);
function invalidateBranch(){
    ++branchDesk.run;
    branchDesk.preview=null;
    el('branchReview').hidden=true;
    set('branchNotice','');
    set('branchCount','已选 '+(checked('branchMembers').length+(value('branchLeader')?1:0))+' 个服');
}
function branchChoices(selected){
    const leader=branchDesk.servers.find(s=>s.id===value('branchLeader'));
    const peers=branchDesk.servers.filter(s=>s.id!==leader?.id&&s.game_kind===leader?.game_kind&&
        (!s.branch_id||s.branch_id===branchDesk.edit?.id));
    checks('branchMembers',peers.map(s=>[s.id,s.name]),selected);
    if(!peers.length)set('branchMembers','没有可加入的同游戏分服。已加入其他组的服请先移出原组。');
    const game=leader?.game_kind==='classified';
    for(const input of el('branchFeatures').querySelectorAll('input')){
        const disabled=!game&&['admins','native','titles','hours','native_bans'].includes(input.value);
        input.disabled=disabled;
        if(disabled)input.checked=false;
    }
    el('branchPreview').disabled=!peers.length;
    invalidateBranch();
}
function editBranch(group){
    branchDesk.edit=group;
    el('branchName').value=group?.name||'';
    set('branchHeading',group?'编辑分服组':'新建分服组');
    const choices=branchDesk.servers.filter(s=>!s.branch_id||s.branch_id===group?.id);
    options('branchLeader',choices.map(s=>[s.id,s.name]));
    if(group)el('branchLeader').value=group.leader;
    const optionsList=el('branchFeatures');
    checks('branchFeatures',branchOptions.map(([key,title])=>[key,title]),group?.features||[]);
    Array.from(optionsList.children).forEach((label,index)=>{
        const copy=textNode('span','');
        copy.append(textNode('strong',branchOptions[index][1]),textNode('small',branchOptions[index][2]));
        label.lastChild.replaceWith(copy);
    });
    branchChoices(choices.filter(s=>s.branch_id).map(s=>s.id));
}
async function applyBranchAction(group,action){
    await branchCall({id:group.id,revision:group.revision,action});
    await reload();
    await loadBranches(group.id);
    set('status',action==='delete'?'分服组已解散':action==='pause'?'已暂停分服同步':'已恢复分服同步');
}
async function loadBranches(focus){
    const run=++branchDesk.run;
    const data=await branchCall();
    if(run!==branchDesk.run||state.active!=='branches')return;
    Object.assign(branchDesk,data);
    tableAt('branchList',['分服组','主服','分服','同步项目','操作'],data.groups.map(g=>{
        const members=data.servers.filter(s=>s.branch_id===g.id);
        const primary=members.find(s=>s.id===g.leader);
        const other=members.filter(s=>s!==primary);
        const buttons=textNode('div','','row-actions');
        buttons.append(operationButton('编辑',()=>{
            editBranch(g);el('branchHeading').scrollIntoView({block:'center'});
        }),operationButton(g.enabled?'暂停':'恢复',()=>applyBranchAction(g,g.enabled?'pause':'resume'),
            g.enabled?'暂停后收回继承的身份和权限，保留已写入的处罚、模板和规则。继续吗？':'按现有范围恢复同步并合并规则和模板，继续吗？'),
            operationButton('解散',()=>applyBranchAction(g,'delete'),'解散 '+g.name+'？继承的身份和权限会收回，已登记的处罚、模板和规则保留。'));
        return [[textNode('strong',g.name),textNode('small',!g.enabled?'已暂停':other.length?'同步已开启':'等待添加分服')],
            primary?.name||'已移出',other.map(s=>s.name).join('、')||'无',
            branchOptions.filter(([key])=>g.features.includes(key)).map(x=>x[1]).join('、'),buttons];
    }),'还没有分服组。选择同一社区的主服和分服，预览后再启用。');
    editBranch(data.groups.find(g=>g.id===focus)||data.groups[0]||null);
}
action('newBranch',()=>{editBranch(null);el('branchName').focus();});
el('branchLeader').onchange=()=>{
    const group=branchDesk.edit;
    branchChoices([...checked('branchMembers'),...(group?[group.leader]:[])]);
};
el('branchForm').oninput=event=>{
    const boxes=el('branchFeatures');
    if(event.target.value==='native_bans'&&event.target.checked)boxes.querySelector('[value="bans"]').checked=true;
    if(event.target.value==='bans'&&!event.target.checked)boxes.querySelector('[value="native_bans"]').checked=false;
    if(event.target.value==='native'&&event.target.checked)boxes.querySelector('[value="admins"]').checked=true;
    if(event.target.value==='admins'&&!event.target.checked)boxes.querySelector('[value="native"]').checked=false;
    invalidateBranch();
};
action('branchForm',async()=>{
    const g=branchDesk.edit;
    const leader=value('branchLeader');
    const draft={...(g?{id:g.id,revision:g.revision}:{}),leader,name:value('branchName'),
        servers:[leader,...checked('branchMembers')],features:checked('branchFeatures')};
    invalidateBranch();
    const run=branchDesk.run;
    try{
        const {stamp,preview}=await branchCall({...draft,action:'preview'});
        if(run!==branchDesk.run)return;
        branchDesk.preview={...draft,stamp};
        tableAt('branchDiff',['逻辑服','新增管理账号','继承的 UID','跳过的 UID'],preview.map(x=>[
            x.name+(x.id===leader?'（主服）':''),String(x.added),
            x.inherited.join('、')||'—',x.skipped.join('、')||'—']));
        const src=branchDesk.servers.find(s=>s.id===leader);
        const notices=['同 UID、重复绑定或缺少分服授权的身份会跳过。保存后生效，游戏内以插件收到策略为准。'];
        if(draft.features.includes('native'))notices.push(src.native_seen?'主服原生扫描时间 '+timeLabel(src.native_seen):'主服尚无原生扫描。直连面板请先在主服「身份头衔」录入，或接入守护。');
        if(draft.features.includes('native_bans'))notices.push('同步新增或延长的有效原生封禁，不补发历史。受保护玩家只记日志。中心解封后，来源服将移除匹配的原生记录。旧记录和冲突需人工核对。');
        else if(draft.features.includes('bans'))notices.push('只联动新登记的手动封禁，不补发历史封禁。');
        if(g)notices.push('移出的服将收回继承权限，已登记的处罚、模板和规则保留。');
        set('branchSummary',notices.join(' '));
        el('branchReview').hidden=false;
        el('branchReview').scrollIntoView({block:'nearest'});
    }catch(error){set('branchNotice',error.message);}
},true);
action('branchSave',async()=>{
    const draft=branchDesk.preview;
    if(!draft)return;
    try{
        const result=await branchCall({...draft,action:'save'});
        await reload();await loadBranches(result.id);
        set('status','已启用分服同步。'+(draft.features.includes('bans')?'主服与分服已开启双向封禁和同批解封。':'')+(draft.features.some(f=>['admins','titles'].includes(f))?'可在分服的「身份头衔」查看继承结果。':''));
    }catch(error){invalidateBranch();set('branchNotice',error.message);}
});
