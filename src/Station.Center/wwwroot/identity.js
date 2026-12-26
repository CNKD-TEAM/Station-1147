// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';

const groupTitle=new TitleEditor('groupTitle'),personalTitle=new TitleEditor('personalTitle');
let activeTitle=groupTitle,identity=null,visibleIdentityServer='';
let savedColors=[];
const managementText={all:'全部',giveitem:'给予物品',forceclass:'切换职业',teleport:'传送',bankick:'踢出与封禁',other:'其他原生功能'};
const selectIdentityGroup=()=>identity?.groups.find(g=>g.id===v('identityGroup'));
const selectIdentityMember=()=>identity?.members.find(m=>m.uid===v('identityPlayerUid').trim());

function xSwatch(color,callback) {
    const button=document.createElement('button');
    button.type='button';button.className='identity-swatch';button.style.backgroundColor=color;
    button.title=color;button.setAttribute('aria-label',color);
    button.onpointerdown=event=>event.preventDefault();
    button.onclick=callback;return button;
}

function showIdentityPalette() {
    $('identityTable').replaceChildren(...identityColors.map(color=>xSwatch(color,()=>{
        const input=activeTitle.editEnd?activeTitle.end:activeTitle.color;
        input.value=color;
        input.dispatchEvent(new Event('input'));
    })));
    $('personalSwatches').replaceChildren(...savedColors.map((color,index)=>xSwatch(color,()=>{
        savedColors.splice(index,1);showIdentityPalette();
    })));
}

function showIdentityGroup() {
    const group=selectIdentityGroup();
    $('identityGroupId').value=group?.number??'';
    $('identityGroupName').value=group?.name??'';
    for(const option of $('identityRights').options)option.selected=(group?.rights||[]).includes(option.value);
    groupTitle.load(group?.title);
}
function showIdentityMember() {
    const member=selectIdentityMember();
    $('identityMemberGroup').value=member?.group_id??'';
    $('identityTitleId').value=member?.title_number??'';
    const rights=member?.effective_rights||[];
    $('identityEffective').textContent=member?'当前继承权限 · '+(rights.length?rights.map(key=>managementText[key]||key).join('、'):'无'):'';
    personalTitle.load(member?.custom_title);
}

async function loadIdentity(server,id) {
    const visible=server.role==='owner'&&server.game_kind==='classified';
    $('identityPanel').hidden=!visible;
    if(!visible){visibleIdentityServer='';identity=null;return}
    const state=await api('servers/'+id+'/identity');
    if(v('servers')!==id)return;
    if(visibleIdentityServer!==id){
        for(const input of ['identityGroup','identityPlayerUid','identityPalette','identityPaletteName'])$(input).value='';
        savedColors=[];
    }
    visibleIdentityServer=id;
    identity=state;
    $('identityGroupStart').value=state.settings?.group_start||1;
    $('identityTitleStart').value=state.settings?.title_start||1;
    $('identityNative').textContent=state.settings?.native_seen
        ?'原生组 ID 已保留 '+state.settings.reserved+' 个'
        :'等待节点上报 admins.ini 的原生组号';
    options('identityRights',state.allowedRights.map(key=>[key,managementText[key]||key]));
    options('identityGroup',[['','新建身份组'],...state.groups.map(g=>[g.id,g.number+' · '+g.name])]);
    options('identityMemberGroup',[['','无身份组'],...state.groups.map(g=>[g.id,g.number+' · '+g.name])]);
    $('identityExisting').replaceChildren(...state.members.map(m=>new Option(m.uid,m.uid)));
    options('identityPalette',[['','自定义颜色预设'],...titlePresets.map(p=>[p.id,p.name]),...state.palettes.map(p=>[p.id,p.name])]);
    showIdentityGroup();showIdentityMember();showIdentityPalette();
}

async function changeIdentity(action,fields) {
    const preserve=action.startsWith('palette.')||action==='settings';
    const groupDraft=preserve?groupTitle.parts():null,personDraft=preserve?personalTitle.parts():null;
    const response=await api(path('identity'),{action,...fields});
    await loadIdentity(servers.find(s=>s.id===v('servers')),v('servers'));
    if(preserve){groupTitle.load(groupDraft);personalTitle.load(personDraft)}
    if(action==='palette.save'&&response.result?.id){$('identityPalette').value=response.result.id;$('identityPalette').onchange()}
    message('已保存，等待游戏节点同步');
}
function identityNumber(id){
    const value=v(id);
    return value===''?null:Number(value);
}

$('identityGroup').onchange=showIdentityGroup;
$('identityPlayerUid').onchange=showIdentityMember;
function applyIdentityPreset(editor,preset){
    editor.color.value=preset.colors[0];
    editor.end.value=preset.colors[1]||'#FFFF00';
    editor.mode=preset.gradient?'gradient':preset.colors.length===1?'solid':'mix';
    editor.paint(preset.colors,!!preset.gradient);
}
for(const [prefix,editor] of [['groupTitle',groupTitle],['personalTitle',personalTitle]]){
    const activate=end=>{
        activeTitle=editor;
        editor.editEnd=end;
        $('identityColorTarget').textContent=(prefix==='groupTitle'?'组头衔':'个人头衔')+' · 色表正在修改第'+(end?'二':'一')+'色';
    };
    editor.field.addEventListener('focus',()=>activate(false));
    const paint=mode=>{
        editor.mode=mode;
        editor.paint(mode==='solid'?[editor.color.value]:[editor.color.value,editor.end.value],mode==='gradient');
    };
    for(const input of [editor.color,editor.end]){
        input.addEventListener('focus',()=>activate(input===editor.end));
        input.addEventListener('input',()=>{
            const mode=editor.mode||'solid';
            if([editor.color.value,editor.end.value].every(c=>/^#[0-9a-f]{6}$/i.test(c)))
                paint(input===editor.end&&mode==='solid'?'gradient':mode);
        });
    }
    btn(prefix+'Solid',()=>paint('solid'));
    btn(prefix+'Gradient',()=>paint('gradient'));
    btn(prefix+'Rainbow',()=>editor.paint(rainbowColors));
    btn(prefix+'Couple',()=>paint('mix'));
    btn(prefix+'ApplyPreset',()=>{
        const palette=titlePresets.find(p=>p.id===v('identityPalette'))||identity?.palettes.find(p=>p.id===v('identityPalette'));
        if(!palette)throw Error('请选择一个颜色预设');
        applyIdentityPreset(editor,palette);
    });
}
btn('identityStarts',()=>changeIdentity('settings',{groupStart:identityNumber('identityGroupStart'),titleStart:identityNumber('identityTitleStart')}));
btn('identityGroupSave',async()=>{
    const group=selectIdentityGroup();
    const response=await api(path('identity'),{
        action:group?'group.edit':'group.create',groupId:group?.id,revision:group?.revision,
        number:identityNumber('identityGroupId'),name:v('identityGroupName'),title:groupTitle.parts(),rights:selected('identityRights')
    });
    await loadIdentity(servers.find(s=>s.id===v('servers')),v('servers'));
    if(response.result?.id){$('identityGroup').value=response.result.id;showIdentityGroup()}
    message('组已保存，等待游戏节点同步');
});
btn('identityGroupDelete',async()=>{
    const group=selectIdentityGroup();
    if(group&&await StationFeedback.decide('删除身份组','删除此身份组？成员权限将被收回，个人头衔仍保留。'))
        await changeIdentity('group.delete',{groupId:group.id,revision:group.revision});
});
btn('identityMemberSave',()=>changeIdentity('member.save',{
    uid:v('identityPlayerUid').trim(),groupId:v('identityMemberGroup')||null,title:personalTitle.parts(),
    number:identityNumber('identityTitleId'),revision:selectIdentityMember()?.revision
}));
btn('identityRemoveGroup',async()=>{
    const member=selectIdentityMember();
    if(member&&await StationFeedback.decide('移除身份组','移除该玩家的身份组？个人头衔继续保留。')){
        await changeIdentity('member.save',{uid:member.uid,groupId:null,title:idArray(member.custom_title),revision:member.revision});
    }
});
btn('identityClearTitle',async()=>{
    const member=selectIdentityMember();
    if(member)await changeIdentity('member.save',{uid:member.uid,groupId:member.group_id,title:[],revision:member.revision});
});
$('identityPalette').onchange=()=>{
    const builtin=titlePresets.find(p=>p.id===v('identityPalette'));
    if(builtin)applyIdentityPreset(activeTitle,builtin);
    const p=identity?.palettes.find(item=>item.id===v('identityPalette'));
    $('identityPaletteName').value=p?.name??'';
    savedColors=p?[...p.colors]:[];showIdentityPalette();
};
btn('identityKeepColor',()=>{
    const color=v('identitySample').trim().toUpperCase();
    if(!/^#[0-9A-F]{6}$/.test(color)||savedColors.length>=24)throw Error('请输入 #RRGGBB，预设最多 24 个色块');
    savedColors.push(color);showIdentityPalette();
});
btn('identitySavePalette',()=>changeIdentity('palette.save',{paletteId:identity?.palettes.find(p=>p.id===v('identityPalette'))?.id??null,name:v('identityPaletteName'),colors:savedColors}));
btn('identityDeletePalette',async()=>{if(identity?.palettes.some(p=>p.id===v('identityPalette'))){await changeIdentity('palette.delete',{paletteId:v('identityPalette')});$('identityPalette').onchange()}});


