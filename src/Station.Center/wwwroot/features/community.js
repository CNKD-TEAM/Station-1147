// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
function showDuties(model){
    const box=el('myDuties'),duties=model.duties||[];
    box.hidden=!duties.length;
    box.replaceChildren(textNode('h2','我的运维授权'));
    if(model.role!=='platform'&&duties.length){
        box.append(textNode('p','运维操作需使用同一邮箱从中心入口登录。'),operationButton('切换到中心登录',async()=>{
            await call('logout',{});
            location.assign('/workspace.html?login=platform');
        },'将退出当前会话并切换到中心登录，继续吗？'));
    }
    for(const d of duties){
        const row=textNode('div','','section-toolbar');
        row.append(textNode('strong',d.name+' · '+({observer:'观察员',operator:'运维员',supervisor:'运维主管'}[d.duty]||d.duty)));
        if(model.role==='platform'){
            const link=textNode('a','进入服务器控制');
            link.href='/v2/fleet.html?server='+encodeURIComponent(d.id);
            row.append(link);
        }
        box.append(row);
    }
}
async function selectedBranch(server){
    const {servers,groups}=await call('admin/branches');
    const current=servers.find(s=>s.id===server);
    const group=groups.find(g=>g.id===current?.branch_id);
    const members=group?servers.filter(s=>s.branch_id===group.id):[];
    return {current,group,members,leader:members.find(s=>s.id===group?.leader)};
}
async function showRankScope(server,run){
    const scope=el('rankScope');
    scope.replaceChildren();el('rankTitles').replaceChildren();
    if(!state.view.workspace?.owns||state.view.role!=='owner')return;
    el('rankTitles').append(operationButton('查看本服身份头衔',()=>selectTitleServer(server)));
    const info=await selectedBranch(server).catch(()=>null);
    if(run!==communityRun||state.active!=='staffRank')return;
    if(!info){set('rankScope','暂时无法核对统计范围，请刷新重试。');return;}
    const {current,group,members}=info;
    if(group?.enabled&&group.features.includes('hours')&&members.length>1){
        scope.append(textNode('strong',group.name+' · 分服合并榜'),
            textNode('p','统计范围包含 '+members.map(x=>x.name).join('、')+'。同一 UID 的重叠时段只算一次，切换登记服不会拆分榜单。'));
    }else if(current)set('rankScope','统计范围为 '+current.name+'。');
}
const communityGet=(view,params={})=>call('admin/community?'+new URLSearchParams({view,...params}));
const communityPost=(action,server,params)=>call('admin/community',{action,server,...params});
async function openStaffDialog(email='',space=''){
    const rows=await communityGet('spaces');
    el('staffEmail').value=email;
    options('staffSpace',Array.from(new Map(rows.map(x=>[x.id,x.name+' · '+x.owner]))));
    if(space)el('staffSpace').value=space;
    function teams(){
        const teams=rows.filter(x=>x.id===value('staffSpace')&&x.team);
        options('staffTeam',[['','请选择权限组'],...teams.map(x=>[x.team,x.team_name+' · 等级 '+x.priority])]);
        set('inviteMessage',teams.length?'':'请先由服主在成员管理中创建权限组。');
        el('inviteSubmit').disabled=!teams.length;
    }
    teams();
    el('staffSpace').onchange=teams;
    el('staffDialog').showModal();
}
action('addStaff',()=>openStaffDialog());
action('closeStaff',()=>el('staffDialog').close());
action('staffInvite',async()=>{
    try{
        await call('admin/member',{workspace:value('staffSpace'),email:value('staffEmail'),group:value('staffTeam'),action:'assign'});
    }catch(e){set('inviteMessage',e.message);return;}
    el('staffDialog').close();
    if(state.active==='accounts')await loadAccounts(accountList.page);
    if(state.active==='workspaces')await loadWorkspaces();
    set('status','已将成员加入所选空间。');
},true);
let communityRun=0, banPageIndex=0;
const nativeReleaseLabels={
    offline:'来源服离线，重连后核对',overdue:'超过 60 秒未确认，请核对来源服插件与名单',
    pending:'等待来源服确认',removed:'来源服已移除该条封禁',absent:'来源服已确认该条不存在',
    active:'来源服仍有该批封禁',expired:'来源服封禁已到期',legacy:'旧记录，请在来源服核对',
    detached:'来源服归属已变，请人工核对',conflict:'原生名单不匹配，未移除',failed:'来源服保存失败，请人工核对'
};
function clearBotKey(){el('keySecret').value='';el('keyResult').hidden=true;}
action('hideSecret',clearBotKey);
window.addEventListener('pagehide',clearBotKey);
async function loadCommunity(page){
    const run=++communityRun;
    clearBotKey();
    if(page==='botKeys')return loadOwnerKey(run);
    if(page==='staffRank'){
        set('subtitle','按登记的游戏 UID 统计在线时长，分服组可合并排行。');
        el('rankScope').replaceChildren();el('rankTitles').replaceChildren();
    }
    const servers=(await communityGet('servers',{for:page})).filter(x=>page==='bans'||x.game_kind==='classified');
    if(run!==communityRun||page!==state.active)return;
    if(page==='bans'){
        setupBanDesk(servers);
        const select=el('bansServer'),current=select.value;
        const groups=new Map();
        for(const s of servers)if(s.branch_id){
            if(!groups.has(s.branch_id))groups.set(s.branch_id,{name:s.branch_name,names:[]});
            groups.get(s.branch_id).names.push(s.name);
        }
        const byGroup=document.createElement('optgroup'),byServer=document.createElement('optgroup');
        byGroup.label='按分服组查看';byServer.label='按逻辑服查看';
        for(const [id,g] of groups){
            const option=new Option(g.name+'（'+g.names.length+' 服）','branch:'+id);
            option.title=g.names.join('、');byGroup.append(option);
        }
        for(const s of servers)byServer.append(new Option(s.name,s.id));
        select.replaceChildren(...(groups.size?[byGroup]:[]),byServer);
        if([...select.options].some(o=>o.value===current))select.value=current;
        const link=new URL(location.href),uid=link.searchParams.get('restriction');
        if(uid&&/^\d{1,32}$/.test(uid)){
            const requested=link.searchParams.get('server');
            link.searchParams.delete('restriction');
            history.replaceState(history.state,'',link);
            if(!servers.some(x=>x.id===requested))throw Error('当前无权核对此服的记录。');
            select.value=requested;
            el('bansQuery').value=uid;
            banPageIndex=0;
            await communityRows();
            if(communityRun===run+1&&state.active==='bans')await restrictionDetails(uid,{server:requested},communityRun);
            return;
        }
    }else options(page+'Server',servers.map(s=>[s.id,s.name]));

    banPageIndex=0;
    await communityRows();
}
async function communityRows(){
    const page=state.active,run=++communityRun;
    const target={staffRank:'rankRows',bans:'banRows'}[page];
    if(!target)return;
    const server=value(page+'Server'),platform=state.view.platform;
    const grouped=page==='bans'&&server.startsWith('branch:');
    el('banPanel').hidden=grouped||!server||!(platform||has('ban.issue'));
    el('rankAdd').hidden=!server;
    el('rankRequests').replaceChildren();set('rankClock','');
    if(!server){set(target,'没有可用的逻辑服。');return;}
    set(target,'正在读取…');
    if(page==='bans'){
        const data=await communityGet('bans',{...(grouped?{branch:server.slice(7)}:{server}),q:value('bansQuery'),status:value('bansStatus'),page:banPageIndex});
        if(run!==communityRun)return;
        el('branchBanHint').dataset.stamp=data.branchStamp||'';
        el('branchBanHint').hidden=!grouped&&!data.branches?.length;
        set('branchBanHint',grouped?'同批封禁合并显示。新增本服封禁请先选具体逻辑服。':data.branches?.length?'新增封禁将自动同步至 '+data.branches.join('、'):'');
        tableAt(target,['玩家','范围','封禁理由','操作人','处罚时间','到期时间','状态','操作'],data.rows.map(row=>{
            const scope=row.proposal_id?'全局':row.ban_group_id?'服务器组':row.branch_batch?'分服组':row.coop_batch?'合作组':'本服';
            const status=row.revoked?'已解除':row.expires&&Date.parse(row.expires)<=Date.now()?'已到期':'有效';
            const canRevoke=status==='有效'&&!row.proposal_id&&!row.ban_group_id&&(platform||has('ban.revoke'));
            const records=row.records||[{id:row.id,server,at:row.at}];
            const actionFor=entry=>operationButton('解封',async()=>{
                const promptText=row.native_ban
                    ? row.native_release==='active'
                        ? '将解除当前可同步分服的同批封禁。来源服收到解封后只移除匹配的原生记录'
                        : '将解除当前可同步分服的同批封禁。'+(nativeReleaseLabels[row.native_release]||'请在来源服核对原生记录')
                    :row.branch_batch?'将解除当前可同步分服的同批封禁':'将解除本服的这条封禁';
                const reason=await StationFeedback.decide('解除封禁',promptText+'（'+timeLabel(entry.at)+'）'+(records.length>1?'，其余批次仍然生效':'')+'。','reason');
                if(!reason?.trim())return;
                const body={penaltyId:entry.id,player:row.player,reason:reason.trim()};
                if(platform)await communityPost('ban.revoke',entry.server,body);
                else await serverApi(entry.server,'revoke',body);
                await communityRows();
            });
            const toolsFor=entry=>{
                const tools=banDeskActions(row,entry,status,canRevoke?actionFor(entry):null);
                const box=typeof tools==='string'?textNode('div','','record-actions'):tools;
                const uid=row.player.split('@')[0];
                if(/^\d{1,32}$/.test(uid))box.append(operationButton('核对限制',()=>restrictionDetails(uid,grouped?{branch:server.slice(7)}:{server},communityRun)));
                return box.childElementCount?box:'—';
            };
            let actions=toolsFor(records[0]);
            if(records.length>1){
                actions=document.createElement('details');
                actions.append(textNode('summary',records.length+' 次记录'));
                for(const entry of records){
                    const line=textNode('div',timeLabel(entry.at)+' ');
                    line.append(toolsFor(entry));
                    actions.append(line);
                }
            }
            const chip=textNode('span',scope,'scope-chip');if(row.proposal_id)chip.classList.add('global');
            const range=grouped?[chip,textNode('small',row.affected.join('、'))]:chip;
            const states=[textNode('span',row.revoked&&row.native_ban?'中心已解除':status,'ban-state'+(status==='有效'?' active':''))];
            if(row.revoked){
                if(row.native_ban)states.push(textNode('small',nativeReleaseLabels[row.native_release]||'请在来源服核对'));
                states.push(textNode('small',(row.revoker_name||'')+' '+timeLabel(row.revoked)));
            }
            return [playerLabel(row.player.replace(/@classified$/,''),row.nickname),range,row.original,row.actor_name,
                timeLabel(row.at),row.expires?timeLabel(row.expires):'永久',states,actions];
        }),'没有符合条件的封禁。');
        el('banBack').disabled=!banPageIndex;el('banNext').disabled=!data.more;
        set('banPage','第 '+(banPageIndex+1)+' 页');
    }else if(page==='staffRank'){
        const member=state.view.role==='member';
        await showRankScope(server,run);
        if(run!==communityRun)return;
        el('rankLabel').parentElement.hidden=member;
        if(member)set('rankScope','仅统计你有权查看的服务器。启用时长同步的分服合并排名，重叠时段只算一次。');
        set('rankSubmit',member?'提交给服主':'添加或更新');
        const requests=await communityGet('requests',{server});
        if(run!==communityRun)return;
        if(member)set('rankRequests',requests.length?'UID '+requests[0].uid+' 正在等待服主添加。':'提交本人的游戏 UID，由服主核实后加入时长榜。');
        else if(requests.length)tableAt('rankRequests',['申请人','提交的 UID','核实后处理'],requests.map(x=>[
            x.name,x.uid,['approve','decline'].map(op=>operationButton(op==='approve'?'添加到榜单':'拒绝',async()=>{
                await communityPost(op,server,{account:x.account,player:x.uid});await communityRows();
            }))
        ]));
        const rows=await communityGet('rank',{server,days:value('rankDays')});
        if(run!==communityRun)return;
        renderRankTable(server,rows);
    }
}
function renderRankTable(server,rows){
    const target='rankRows';
    const member=state.view.role==='member';
    const columns=['排名','成员','游戏 UID','在线时长'];
    if(!member)columns.push('操作');
    tableAt(target,columns,rows.map((x,i)=>{
        const cells=[String(i+1),x.label||x.nickname||'未设置',x.uid,
        Math.floor(x.seconds/3600)+' 小时 '+Math.floor(x.seconds%3600/60)+' 分 '+x.seconds%60+' 秒'];
        if(!member)cells.push(x.local_entry===false?'其他分服录入':operationButton('移出榜单',async()=>{await communityPost('untrack',server,{player:x.uid});await communityRows();},'移出榜单？进出服记录会保留。'));
        return cells;
    }),member?'当前统计范围尚未登记管理 UID。':'当前统计范围尚未登记管理 UID。添加一名成员后即可查看已有的进出服时长。');
    set('rankClock','更新于 '+new Date().toLocaleTimeString('zh-CN',{hour12:false})+' · 每 30 秒刷新');
}
let rankRefreshing=false;
async function refreshRankTime(){
    const run=communityRun,server=value('staffRankServer'),days=value('rankDays');
    const current=()=>run===communityRun&&state.active==='staffRank'&&
        !document.hidden&&server&&value('staffRankServer')===server&&days===value('rankDays')&&
        !el('staffRank').hidden&&!el('rankRows').contains(document.activeElement);
    if(rankRefreshing||!current()||!el('rankDays').checkValidity())return;
    rankRefreshing=true;
    try{
        const rows=await communityGet('rank',{server,days});
        if(current())renderRankTable(server,rows);
    }catch{if(current())set('rankClock','暂时无法更新，保留上次结果。');}
    finally{rankRefreshing=false;}
}
setInterval(refreshRankTime,30000);
document.addEventListener('visibilitychange',refreshRankTime);
for(const id of ['bansServer','staffRankServer','bansStatus'])el(id).onchange=()=>{
    banPageIndex=0;clearBotKey();el('banAdd').reset();el('rankAdd').reset();
    communityRows().catch(e=>set('status',e.message));
};
action('rankFilter',communityRows,true);
action('rankAdd',async()=>{
    await communityPost(state.view.role==='member'?'apply':'track',value('staffRankServer'),{player:value('rankUid'),label:value('rankLabel')});
    el('rankAdd').reset();await communityRows();
},true);
let ownerKey=null,keyBusy=false
function paintOwnerKey(){
    set('keyState',ownerKey?'已启用':'未启用')
    set('keyRows',ownerKey?'当前 Key 尾号 '+ownerKey.suffix+' · 生成于 '+timeLabel(ownerKey.created):'尚未生成 Key')
    set('keyAdd',ownerKey?'重置 Key':'生成 Key')
    el('revokeKey').hidden=!ownerKey
    el('keyAdd').disabled=el('revokeKey').disabled=keyBusy
}
async function loadOwnerKey(run){
    ownerKey=null
    el('keyAdd').disabled=true;el('revokeKey').hidden=true
    set('keyMessage','');set('keyRows','');set('keyState','正在读取')
    el('keyEndpoint').value=location.origin+'/bot/v1/query'
    const rows=await communityGet('keys')
    if(run!==communityRun||state.active!=='botKeys')return
    ownerKey=rows[0]||null;paintOwnerKey()
}
async function changeOwnerKey(revoke){
    if(keyBusy||state.active!=='botKeys'||(revoke&&!ownerKey))return
    if(ownerKey&&!await StationFeedback.decide(revoke?'撤销密钥':'重置密钥',revoke?'撤销后，使用此 Key 的机器人将无法查询。确定撤销？':'重置后原 Key 立即失效，请及时更新插件配置。确定重置？'))return
    const run=communityRun
    keyBusy=true;paintOwnerKey();clearBotKey();set('keyMessage','')
    try{
        const result=await call('admin/community',{action:revoke?'key.revoke':ownerKey?'key.reset':'key.create',key:ownerKey?.id})
        if(run!==communityRun||state.active!=='botKeys')return
        ownerKey=result.key?{id:result.id,suffix:result.key.slice(-6),created:new Date().toISOString()}:null
        if(result.key){el('keySecret').value=result.key;el('keyResult').hidden=false}
        else set('keyMessage','已撤销，原 Key 已失效。')
    }finally{
        keyBusy=false
        if(state.active==='botKeys')paintOwnerKey()
    }
}
action('keyAdd',()=>changeOwnerKey(false))
action('revokeKey',()=>changeOwnerKey(true))
for(const [button,field] of [['copyEndpoint','keyEndpoint'],['copySecret','keySecret']]){
    action(button,async()=>{
        if(!el(field).value)return
        try{await navigator.clipboard.writeText(el(field).value);set('keyMessage',field==='keySecret'?'Key 已复制，请勿发送到群聊。':'API 地址已复制。')}
        catch{el(field).focus();el(field).select();set('keyMessage','已选中，请手动复制。')}
    })
}
action('banLookup',async()=>{banPageIndex=0;await communityRows();},true);
el('banBack').onclick=()=>{banPageIndex=Math.max(0,banPageIndex-1);communityRows().catch(e=>set('status',e.message));};
el('banNext').onclick=()=>{banPageIndex++;communityRows().catch(e=>set('status',e.message));};
action('banAdd',async()=>{
    if(value('bansServer').startsWith('branch:'))throw Error('请先选择具体逻辑服');
    const server=value('bansServer'),body={branchStamp:el('branchBanHint').dataset.stamp||'',player:value('banUid'),duration:value('banLength'),requestId:crypto.randomUUID()};
    if(!await StationFeedback.decide('执行封禁','确认在 '+el('bansServer').selectedOptions[0].text+' 封禁 '+body.player+'，时长 '+body.duration+'？ '+el('branchBanHint').textContent))return;
    if(state.view.platform)await communityPost('ban.create',server,{...body,reason:value('banNote')});
    else await serverApi(server,'penalties',{...body,kind:'ban',original:value('banNote')});
    el('banAdd').reset();banPageIndex=0;el('bansQuery').value='';el('bansStatus').value='';
    await communityRows();
},true);
