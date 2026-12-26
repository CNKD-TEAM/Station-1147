// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
let nativeGeneration=0;
function closeNativeMigration(){
    nativeGeneration++;
    el('nativeMigration').hidden=true;
    el('nativeBody').replaceChildren();
    set('nativeMessage','');
}
async function openNativeMigration(serverId,receipt=''){
    const server=state.view.servers.find(s=>s.id===serverId&&s.game_kind==='classified');
    if(!server||!state.view.workspace?.owns)return;
    const panel=el('nativeMigration'),body=el('nativeBody');
    const generation=++nativeGeneration;
    selectedInstance=serverId;
    panel.dataset.server=serverId;
    panel.hidden=false;
    renderInstanceStatus();
    body.replaceChildren();
    set('nativeHeading',server.name+' · 老服迁移');
    set('nativeMessage',receipt+' 正在读取预览…');
    panel.scrollIntoView({block:'start'});
    const route='admin/native/'+serverId;
    let view;
    try{view=await call(route);}
    catch(error){if(generation===nativeGeneration)set('nativeMessage',receipt+' '+error.message);return;}
    if(generation!==nativeGeneration)return;
    const update=operationButton('下载插件和守护程序',()=>openNodePackage(serverId));
    if(!view.ready){
        set('nativeMessage','还没有扫描结果。请使用 D.5.16 或以上的守护程序，启动后约 30 秒再刷新。已绑定的服只需更新守护 EXE，保留配置和凭据。');
        body.append(update);return;
    }
    const {scan,plan,history}=view;
    requestAnimationFrame(()=>{if(generation===nativeGeneration)panel.scrollIntoView({block:'start'});});
    const modes={once:'手动导入',watch:'自动追加',center:'中心托管'};
    set('nativeMessage',receipt+' '+modes[scan.mode]+' · 上次扫描 '+timeLabel(scan.seen)+(scan.fresh?'':' · 扫描已过期，等待当前节点重新上报'));
    if(!scan.fresh)body.append(update);
    const counts=textNode('div','','native-counts');
    const entries=Object.entries(plan.candidates);
    const conflicts=entries.filter(([,nums])=>nums.length>1);
    const memberCount=textNode('strong',entries.length-conflicts.length);
    for(const [key,val] of [['新增组或头衔',plan.groups.length],['新成员',memberCount],['本服封禁',plan.bans.length],['重复或跳过',plan.skipped]]){
        const box=textNode('div',key);
        box.append(val instanceof Node?val:textNode('strong',val));counts.append(box);
    }
    body.append(counts,textNode('p','只追加本服数据，保留原编号。原文件保持不变，中心不会创建网站账号。旧封禁仍受游戏原文件约束，到期记录仅进入历史。'));
    const section=(label,expanded=false)=>{
        const details=document.createElement('details');
        details.open=expanded;
        details.append(textNode('summary',label));body.append(details);return details;
    };
    const save=async(args,question)=>{
        if(generation!==nativeGeneration||!await StationFeedback.decide(args.action==='import'?'导入配置':'切换模式',server.name+' · '+question))return;
        const buttons=[...body.querySelectorAll('button')];
        buttons.forEach(b=>b.disabled=true);
        let report;
        try{
            const result=await call(route,{stamp:scan.stamp,version:scan.version,check:view.check,...args});
            report=args.action==='rollback'?'已撤回该批次，自动追加已关闭。':args.action==='mode'?'迁移方式已更新。':
                '已导入 '+result.groups+' 个组或头衔、'+result.members+' 名成员、'+result.bans+' 条本服封禁。';
        }catch(error){
            buttons.forEach(b=>b.disabled=false);
            if(generation===nativeGeneration){set('nativeMessage',error.message);panel.scrollIntoView({block:'start'});}
            return;
        }
        if(generation===nativeGeneration)await openNativeMigration(serverId,report);
    };
    if(scan.mode!=='once')body.append(operationButton(scan.mode==='watch'?'停止自动追加':'解除中心托管',()=>
        save({action:'mode',mode:'once'},'切换到手动导入？已导入的数据保留。')));
    const choices={},personal=new Set();
    const names=new Map(plan.groups.map(g=>[g.number,g.name]));
    if(conflicts.length){
        const list=section('同一 UID 对应多个组 · '+conflicts.length,true);
        for(const [uid,numbers] of conflicts){
            const line=textNode('label','UID '+uid),select=document.createElement('select');
            select.add(new Option('本次跳过','0'));
            for(const n of numbers)select.add(new Option('#'+n+' '+(names.get(n)||'已导入组'),n));
            select.onchange=()=>{choices[uid]=Number(select.value);
                memberCount.textContent=entries.length-conflicts.length+Object.values(choices).filter(Boolean).length;};
            line.append(select);list.append(line);
        }
    }
    if(plan.issues.length){
        const list=section('需核对的项目 · '+plan.issues.length);
        for(const msg of plan.issues)list.append(textNode('p',msg));
    }
    function grid(label,id,headers,rows){
        if(!rows.length)return;
        const target=document.createElement('div');target.id=id;section(label+' · '+rows.length).append(target);
        tableAt(id,headers,rows,'暂无');
    }
    grid('身份组与彩色头衔','nativeGroups',['原编号','头衔','权限','导入方式'],plan.groups.map(g=>{
        const tag=textNode('span',g.title.length?'':'无头衔','native-color');
        for(const p of g.title){const s=textNode('span',p.text);if(p.color)s.style.color=p.color;tag.append(s);}
        let type='保留身份组';
        if(plan.convertible.includes(g.number)){
            type=textNode('label','');const box=document.createElement('input');box.type='checkbox';
            box.onchange=()=>box.checked?personal.add(g.number):personal.delete(g.number);
            type.append(box,' 转为个人头衔');
        }
        return ['#'+g.number,tag,[g.panel?'面板开启':'面板关闭',g.reservedSlot?'预留位':'',...g.rights].filter(Boolean).join(' · '),type];
    }));
    grid('成员分配','nativeUsers',['游戏 UID','原身份组'],entries.map(([uid,nums])=>[uid,nums.map(n=>'#'+n).join(' / ')]));
    grid('本服封禁与历史','nativeBans',['游戏 UID','理由','到期时间','状态'],plan.bans.map(b=>
        [b.uid,b.reason||'未记录',timeLabel(b.expires),Date.parse(b.expires)>Date.now()?'将生效':'已到期']));
    if(scan.fresh&&scan.mode!=='center'){
        const label=textNode('label','导入后如何处理原文件的后续变化'),mode=document.createElement('select');
        mode.add(new Option('手动导入 · 每次先预览','once'));
        mode.add(new Option('自动追加 · 后续新增权限和本服封禁直接生效','watch'));
        mode.add(new Option('中心托管 · 锁定导入入口，后续在后台维护','center'));
        mode.value=scan.mode;label.append(mode);body.append(label);
        const button=operationButton('一键导入',()=>save({action:'import',mode:mode.value,personal:[...personal],choices},
            '确认导入 '+memberCount.textContent+' 名成员和 '+plan.bans.length+' 条封禁记录？'+
            (mode.value==='watch'?'今后文件中的新增权限和封禁可自动生效。修改和删除请在中心处理。':'')));
        button.className='primary';body.append(button);
    }
    if(history.length){
        const latest=history.find(b=>!b.undone);
        const log=section('导入历史与撤回',true);
        for(const b of history){
            const line=textNode('p',timeLabel(b.created)+(b.automatic?' · 自动':' · 手动')+' · '+b.groups+' 组或头衔 / '+b.members+' 成员 / '+b.bans+' 封禁 '+(b.undone?' · 已撤回':''));
            if(b===latest)line.append(operationButton('撤回本批',()=>save({action:'rollback',batch:b.id},'仅撤回本批新增数据并停止自动追加。原生文件不变，恢复原生权限可能需要重启游戏。')));
            log.append(line);
        }
    }
}
action('openNative',()=>openNativeMigration(selectedInstance));
action('nativeClose',closeNativeMigration);
action('nativeRefresh',()=>openNativeMigration(el('nativeMigration').dataset.server));
