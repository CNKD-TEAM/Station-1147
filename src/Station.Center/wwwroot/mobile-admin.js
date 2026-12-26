// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';

const $ = id => document.getElementById(id);
const hint = text => $('hint').textContent = text;
const val = id => $(id).value;
const mobileTime=StationDuration.mount($('mobileDuration'));
let token = '', servers = [], templates = [], retry, generation = 0;
async function api(path, data) {
    const response = await fetch('/api/'+path, {
        method:data?'POST':'GET', headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},
        body:data?JSON.stringify(data):undefined, signal:AbortSignal.timeout(8000)
    });
    if(!response.ok){
        const result=await response.json().catch(()=>({}));
        throw Error(result.error||(response.status===401?'登录凭据无效':'请求失败 '+response.status));
    }
    return response.json();
}
const route = part => 'servers/'+val('server')+'/'+part;
const rows = (id,text) => {
    const nodes=text.map(value=>{const row=document.createElement('article');row.textContent=value;return row});
    $(id).replaceChildren(...(nodes.length?nodes:[document.createTextNode('暂无记录')]));
};
function setOptions(id,items) {
    const current=val(id);
    $(id).replaceChildren(...items.map(([value,label])=>new Option(label,value,false,current===value)));
}
function renderTemplates(){
    setOptions('template',[['','手动填写'],...templates.filter(t=>t.kind==='both'||t.kind===val('kind')).map(t=>[t.id,(t.tag||'预设')+' · '+t.body])]);
}
async function refresh() {
    const id=val('server'),seq=++generation;
    const [state,raw,logs,live]=await Promise.all(['templates','penalties','audit','live'].map(part=>api('servers/'+id+'/'+part)));
    if(generation!==seq||val('server')!==id)return;
    mobileTime.reset();
    api(route('durations')).then(data=>{if(seq===generation)mobileTime.shortcuts(data[0]?.duration_presets)}).catch(()=>{});
    templates=state;renderTemplates();
    const server=servers.find(s=>s.id===id);
    const players=live.snapshot?.current?JSON.parse(live.snapshot.roster):[];
    labelPlayerInput($('target'),server.game_kind);
    setOptions('online',[['','从在线名单选择'],...players.map(p=>[playerUid(p.Identity),playerLabel(p.Identity,p.Name)])]);
    $('health').textContent=(live.snapshot?.current?'游戏在线 · '+players.length+' 人':'暂无游戏心跳')+(server.process_owner==='platform'?' · 平台托管':'');
    rows('penalties',raw.slice(0,30).map(p=>(p.kind==='ban'?'封禁':'警告')+' · '+playerLabel(p.player,p.nickname)+' · '+new Date(p.at).toLocaleString()+
        (p.revoked?' · 已撤销':p.expires&&Date.parse(p.expires)<=Date.now()?' · 已到期':'')+'\n'+p.original));
    rows('audit',logs.slice(0,30).map(l=>'#'+l.seq+' · '+l.operation+' · '+new Date(l.at).toLocaleString()+'\n'+l.reason));
}
function button(id,action) {
    $(id).onclick=async()=>{
        $(id).disabled=true;
        hint('');
        try{await action()}catch(error){hint(error.message)}finally{$(id).disabled=false}
    };
}
button('enter',async()=>{
    token=val('token').trim();
    servers=await api('servers');
    if(!servers.length)throw Error('该账号没有已授权的管理服务器');
    setOptions('server',servers.map(s=>[s.id,s.name]));
    await refresh();
    $('token').value='';
    $('login').hidden=true;$('panel').hidden=false;
});
button('refresh',refresh);
button('logout',()=>location.reload());
$('server').onchange=()=>{
    $('target').value='';$('reason').value='';$('template').value='';retry=null;
    refresh().catch(error=>hint(error.message));
};
$('online').onchange=()=>{if(val('online'))$('target').value=val('online')};
$('kind').onchange=()=>{renderTemplates();mobileTime.preset(null)};
$('template').onchange=()=>{const t=templates.find(t=>t.id===val('template'));mobileTime.preset(t);if(t)$('reason').value=t.body};
button('submit',async()=>{
    const template=templates.find(t=>t.id===val('template'));
    const payload={kind:val('kind'),player:val('target').trim(),original:val('reason'),duration:mobileTime.read(),
        templateId:template?.id,templateVersion:template?.version};
    if(!payload.player||!payload.original.trim())throw Error('请填写玩家 UID 或游戏账号，并填写理由');
    const key=val('server')+JSON.stringify(payload);
    if(retry?.key!==key)retry={key,id:crypto.randomUUID()};
    await api(route('penalties'),{...payload,requestId:retry.id});
    $('reason').value='';retry=null;
    await refresh();
    hint('中心已登记处罚');
});
