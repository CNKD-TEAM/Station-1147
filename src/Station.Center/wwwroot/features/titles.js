// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
const heads={data:null,server:null,run:0};
const headEditor=new TitleEditor('head');
const currentHeadMember=()=>heads.data?.members.find(row=>row.uid===value('headUid'));
const currentHeadGroup=()=>heads.data?.groups.find(row=>row.id===value('headGroup'));
const nativeRightName={all:'全部原生操作',giveitem:'发放物品',forceclass:'更改角色',teleport:'传送',bankick:'封禁和踢出',other:'其他原生操作'};
function showMemberRights(){
    const group=heads.data?.groups.find(row=>row.id===value('headMemberGroup'));
    const selected=value('headAccount');
    const account=heads.data?.accounts?.find(a=>a.account===selected);
    const has=permission=>!selected||account?.permissions.includes(permission);
    const permits=right=>!selected||(right==='bankick'?has('live.kick')&&has('ban.issue'):
        right==='teleport'?has('live.teleport'):right!=='all'&&has('native.'+right));
    const summary=group?[...(group.panel_access&&has('native.panel')?
        ['管理面板',...group.rights.filter(permits).map(right=>nativeRightName[right]||right)]:[]),
        ...(group.reserved_slot&&has('native.reserved')?['预留入服位']:[])]:[];
    set('headAccountHint',selected==='suspended'?'原授权已收回。继续保留个人头衔，重新授权需明确选择管理成员。':
        account?'仅下发两个组都允许的权限。原生封禁和踢出须同时拥有踢出与封禁权限。':
        '未绑定时仅由游戏身份组决定权限，网页成员变动不会自动撤销独立授权。');
    const uid=value('headUid');
    const nickname=currentHeadMember()?.nickname||(heads.server===value('onlineServer')&&live.players.find(row=>playerUid(row.Identity)===uid)?.Name);
    set('headMemberRights',!uid&&!group?'可单独设置头衔。选择身份组后继承组权限。':
        (uid?playerLabel(uid,nickname)+' · ':'')+(summary.length?'游戏内权限 · '+summary.join('、'):'仅展示头衔，无游戏管理权限。'));
    const member=currentHeadMember();
    const hidden=member?.hide_group_title&&member.group_id===group?.id;
    headEditor.fallback=value('headMode')==='personal'&&!hidden?group?.title:null;
    if(hidden)set('headMemberRights',el('headMemberRights').textContent+' · 组称号已隐藏，可在称号管理的“可恢复”中恢复。');
    headEditor.render();
}
function renderHead(){
    const personal=value('headMode')==='personal';
    el('headPerson').hidden=!personal;
    el('headGroupField').hidden=personal;
    el('headUid').required=personal;
    el('headUid').disabled=!personal;
    heads.lastUid=value('headUid');
    el('headGroupName').required=!personal;
    const member=currentHeadMember();
    const group=currentHeadGroup();
    set('titleEdit',personal?member?'编辑玩家身份':'添加玩家称号':group?'编辑身份组':'新建身份组');
    const groupSize=group?heads.data.members.filter(m=>m.group_id===group.id).length:0;
    const external=personal&&externalHead(value('headUid'));
    set('headSummary',personal?
        external?'该 UID 已有游戏配置或主服身份。只改显示请返回称号列表。建立本服身份将覆盖来源设置。':
        member?playerLabel(member.uid,member.nickname)+' · '+(member.group_name||'无身份组')+' · '+(idArray(member.custom_title).length?'个人设置优先':'跟随身份组'):
        '输入 UID 并填写称号即可。需要授予游戏权限时再展开身份组。':
        group?'本服共 '+groupSize+' 名成员。更改权限会影响组内成员，个人称号优先。':'先填写组名和称号。新建组默认不授予游戏权限。');
    el('headBindings').open=!!(member?.group_id||member?.bound_account||member?.suspended);
    el('headGroupRights').open=!!(group?.panel_access||group?.reserved_slot);
    const waiting=(personal?!member?.title_number:!group)&&!heads.data?.settings?.native_seen;
    options('headAccount',[['',member?.bound_account?'解除绑定并收回游戏身份组':'独立游戏身份（不关联账号）'],
        ...(member?.suspended?[['suspended','原绑定已暂停']]:[]),
        ...(heads.data?.accounts||[]).map(a=>[a.account,a.account_name+' · '+a.team_name+' · 等级 '+a.priority+' · '+a.account.slice(0,6)])]);
    el('headAccount').value=member?.suspended?'suspended':member?.bound_account||'';
    el('headMemberGroup').value=member?.group_id||'';
    showMemberRights();
    el('headGroupName').value=group?.name||'';
    el('headGroupNumber').value=group?.number||'';
    el('headPanelAccess').checked=group?.panel_access||false;
    el('headReservedSlot').checked=group?.reserved_slot||false;
    checks('headNativeRights',Object.entries(nativeRightName),group?.rights||[]);
    el('headDelete').hidden=personal||!group;
    headEditor.load(personal?member?.custom_title:group?.title);
    updateHeadLimit();
    el('headSave').disabled=!heads.data||waiting;
    set('headSave',personal?'保存头衔和所属组':'保存身份组和游戏权限');
    el('headSetup').hidden=!heads.data||!waiting;
    set('headNativeStatus',!heads.data?'正在读取本服身份组…':waiting?'可以先预览配色。首次接入节点并读取原生组号后才能分配新 ID，避免和已有身份组冲突。':'个人头衔优先显示。绑定账号后，权限同时受管理组与游戏身份组限制。');
    restoreHeadColors();
}
function showHeadDelivery(delivery){
    const status=delivery?.confirmed?'插件已回执当前身份策略':delivery?.issued?'策略已下发，等待插件回执':'中心已保存，等待节点拉取';
    set('headDelivery',status+(delivery?.acknowledged_at?' · 最近回执 '+timeLabel(delivery.acknowledged_at):''));
}
action('refreshHeadDelivery',async()=>{
    const server=value('headServer');
    if(!server)return;
    const data=await api('/api/servers/'+encodeURIComponent(server)+'/identity');
    if(value('headServer')===server)showHeadDelivery(data.delivery);
});
function updateHeadLimit(){
    set('headLimit',headEditor.glyphs.length+' / 48');
}
el('headText').addEventListener('input',updateHeadLimit);
async function loadHeads(){
    const server=value('headServer');
    const run=++heads.run;
    heads.data=null;
    if(!server){el('headSave').disabled=true;return;}
    const edit=heads.nextEdit;
    heads.nextEdit=null;
    if(heads.server!==server)el('headUid').value='';
    renderHead();
    const data=await api('/api/servers/'+encodeURIComponent(server)+'/identity');
    if(run!==heads.run||value('headServer')!==server||state.active!=='titles')return;
    heads.server=server;
    heads.data=data;
    showHeadDelivery(data.delivery);
    renderHeadPresets([...titlePresets,...(data.palettes||[])]);
    const groups=data.groups.map(group=>[group.id,group.number+' · '+group.name]);
    options('headGroup',[['','新建身份组'],...groups]);
    options('headMemberGroup',[['','无身份组'],...groups]);
    el('knownHeadUids').replaceChildren(...data.members.map(member=>new Option(playerLabel(member.uid,member.nickname),member.uid)));
    if(edit?.server===server){
        el('headMode').value=edit.mode;
        el(edit.mode==='personal'?'headUid':'headGroup').value=edit.key;
    }
    renderHead();
}
let headSlot=0,headStyle='solid',headPreset='',headSequence=[];
const headSlots=['headColor','headEnd'];
const headStyles={solid:'headSolid',gradient:'headGradient',mix:'headMix'};
function updateHeadControls(){
    const colors=headSlots.map(id=>value(id).toUpperCase());
    for(const [i,id] of ['headFirst','headSecond'].entries()){
        set(id+'Hex',colors[i]);
        el(id).setAttribute('aria-pressed',String(i===headSlot));
    }
    for(const [style,id] of Object.entries(headStyles))el(id).setAttribute('aria-pressed',String(headStyle===style));
    for(const button of el('headPresets').children)button.setAttribute('aria-pressed',String(button.dataset.preset===headPreset));
    for(const button of el('headColors').children)button.setAttribute('aria-pressed',String(button.title===colors[headSlot]));
    set('headColorHelp','预设色表 · 正在修改第'+(headSlot?'二':'一')+'色 '+colors[headSlot]);
}
function restoreHeadColors(){
    const colors=headEditor.glyphs.map(g=>g.color?.toUpperCase());
    // Storage contains the rendered glyphs. Restore a preset only on a complete colour match.
    const preset=colors.length>=2&&heads.presets?.find(item=>{
        const sample=colors.map(()=>({}));
        headEditor.tint(sample,item.colors,item.gradient);
        return sample.every((glyph,i)=>glyph.color===colors[i]);
    });
    if(preset){
        selectHeadPreset(preset);
        return;
    }
    const pair=colors.length>1&&colors.every((color,i)=>color===colors[i%2]);
    headSlot=0;
    headPreset='';
    headStyle=colors.length<2||colors.every(c=>c===colors[0])?'solid':pair?'mix':'gradient';
    el('headColor').value=colors[0]||'#33ffff';
    el('headEnd').value=(headStyle!=='solid'&&(pair?colors[1]:colors.at(-1)))||'#ffff00';
    updateHeadControls();
}
function applyHeadColors(style){
    headPreset='';
    headStyle=style;
    if(style==='solid')headSlot=0;
    headEditor.paint(headSlots.slice(0,style==='solid'?1:2).map(value),style==='gradient');
    updateHeadControls();
}
function selectHeadPreset(preset){
    const colors=preset.colors;
    headPreset=preset.id;
    headSequence=colors.slice();
    headStyle=colors.length>2?'multi':colors.length===1?'solid':preset.gradient?'gradient':'mix';
    headSlot=0;
    el('headColor').value=colors[0];
    el('headEnd').value=colors[1]||'#ffff00';
    headEditor.paint(colors,!!preset.gradient);
    updateHeadControls();
}
function renderHeadPresets(presets){
    heads.presets=presets;
    el('headPresets').replaceChildren(...presets.map(preset=>{
        const button=textNode('button',preset.name);
        button.type='button';
        button.dataset.preset=preset.id;
        const colors=preset.colors;
        button.style.setProperty('--sample',colors.length===1?colors[0]:'linear-gradient(90deg,'+colors.join(',')+')');
        button.onpointerdown=event=>event.preventDefault();
        button.onclick=()=>selectHeadPreset(preset);
        return button;
    }));
}
for(const [i,id] of headSlots.entries()){
    const select=()=>{headSlot=i;updateHeadControls();};
    el(i?'headSecond':'headFirst').onclick=select;
    el(id).addEventListener('focus',select);
    el(id).addEventListener('input',()=>{
        headSlot=i;
        if(headStyle==='multi'){
            headPreset='';
            headSequence[i]=value(id);
            headEditor.paint(headSequence.slice());
            updateHeadControls();
        }else applyHeadColors(i&&headStyle==='solid'?'gradient':headStyle);
    });
}
for(const [style,id] of Object.entries(headStyles))el(id).onclick=()=>applyHeadColors(style);
for(const color of identityColors){
    const button=textNode('button','');
    button.type='button';
    button.title=color;
    button.setAttribute('aria-label',color);
    button.style.backgroundColor=color;
    button.onpointerdown=event=>event.preventDefault();
    button.onclick=()=>{
        const input=el(headSlots[headSlot]);
        input.value=color;
        input.dispatchEvent(new Event('input'));
    };
    el('headColors').append(button);
}
for(const id of ['headMode','headGroup'])el(id).addEventListener('change',renderHead);
function externalHead(uid){
    return heads.data?.nativeTitles?.some(x=>x.uid===uid)||heads.data?.inherited?.some(x=>x.uid===uid);
}
el('headUid').addEventListener('change',()=>{
    if(currentHeadMember()||heads.lastUid||externalHead(value('headUid')))renderHead();
    else showMemberRights();
    heads.lastUid=value('headUid');
});
el('headMemberGroup').addEventListener('change',showMemberRights);
el('headAccount').addEventListener('change',()=>{
    if(!value('headAccount')&&currentHeadMember()?.bound_account)el('headMemberGroup').value='';
    showMemberRights();
});
el('headServer').addEventListener('change',()=>loadHeads().catch(error=>set('status',error.message)));
action('headForm',async()=>{
    if(!heads.data||heads.server!==value('headServer'))throw Error('正在切换逻辑服，请等待加载完成。');
    const server=heads.server,run=heads.run;
    if(value('headMode')==='personal'&&heads.lastUid!==value('headUid')){renderHead();throw Error('UID 已变化，请核对资料后再保存。');}
    headEditor.update();
    if(headEditor.glyphs.length>48)throw Error('称号最多 48 个可见字符。');
    const title=headEditor.parts();
    const member=currentHeadMember(), group=currentHeadGroup();
    const personal=value('headMode')==='personal';
    const payload=personal?
        {action:'member.save',uid:value('headUid'),title,groupId:value('headMemberGroup')||null,number:member?.title_number,revision:member?.revision}:
        {action:group?'group.edit':'group.create',groupId:group?.id,name:value('headGroupName').trim(),number:value('headGroupNumber')?el('headGroupNumber').valueAsNumber:null,
            rights:checked('headNativeRights'),panelAccess:el('headPanelAccess').checked,reservedSlot:el('headReservedSlot').checked,title,revision:group?.revision};
    if(personal){
        if(externalHead(payload.uid)&&!await StationFeedback.decide('建立本服身份','此 UID 已有来源设置。保存将覆盖该 UID 的来源称号和权限。只想修改称号时，请取消并在称号管理中点“修改”。'))return;
        const link=value('headAccount');
        if(link&&link!=='suspended'){
            const account=heads.data.accounts.find(a=>a.account===link);
            if(!account)throw Error('成员信息已变化，请刷新');
            payload.accountId=account.account;
            payload.teamId=account.team;
        }else if(!link&&member?.bound_account){
            if(!await StationFeedback.decide('解除关联','解除当前账号与 UID 的关联，并收回该身份组的权限？个人头衔会保留。'))return;
            payload.accountId=null;
            payload.groupId=null;
        }
    }
    if(state.active!=='titles'||heads.run!==run||server!==value('headServer'))return;
    const result=await api('/api/servers/'+encodeURIComponent(server)+'/identity',payload);
    if(state.active!=='titles'||heads.run!==run||server!==value('headServer'))return;
    await loadHeads();
    if(!personal){el('headGroup').value=result.result.id;renderHead();}
    set('status',personal?'头衔已保存，等待游戏节点同步。':'身份组已保存，等待游戏节点同步。');
},true);
action('headDelete',async()=>{
    const group=currentHeadGroup(),server=heads.server,run=heads.run;
    if(!group||!await StationFeedback.decide('删除身份组','删除 '+group.name+' 并收回其成员的游戏内权限？成员的个人头衔会保留。'))return;
    if(state.active!=='titles'||heads.run!==run||server!==value('headServer'))return;
    await api('/api/servers/'+encodeURIComponent(server)+'/identity',{action:'group.delete',groupId:group.id,revision:group.revision});
    if(state.active!=='titles'||heads.run!==run||server!==value('headServer'))return;
    await loadHeads();
    set('status','身份组已删除，等待游戏节点同步撤权。');
});
