// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
let evidenceRequest=0;
let selectedProposal;
let evidenceUrl;
let proposalQueryVersion=0;
const proposalLabels={Pending:'待审核',Approved:'已通过',Rejected:'已驳回'};
function resetProposal(){
    ++evidenceRequest;
    el('prevEvidence').hidden=el('nextEvidence').hidden=true;
    selectedProposal=null;
    if(evidenceUrl)URL.revokeObjectURL(evidenceUrl);
    evidenceUrl=null;
    el('proposalEvidence').removeAttribute('src');
    el('proposalZoom').hidden=true;
    el('proposalEvidence').hidden=true;
    el('proposalCase').hidden=true;
    for(const panel of el('proposalCase').querySelectorAll('details'))panel.open=false;
}
function setupDirectBan(){
    const host=el('directBanForm'),button=el('directBanButton');
    host.replaceChildren();
    host.hidden=true;
    button.hidden=!state.view.platform;
    button.setAttribute('aria-expanded','false');
    button.onclick=async()=>{
        const opening=host.hidden;
        host.hidden=!opening;
        button.setAttribute('aria-expanded',String(opening));
        if(!opening||host.childElementCount)return;
        const view=state.view;
        button.disabled=true;
        try{
            const sources=await api('/api/platform/global-bans/sources');
            if(view!==state.view||host.hidden)return;
            if(!sources.length){host.append(textNode('p','暂无可关联的逻辑服。'));return;}
            let requestId=crypto.randomUUID();
            host.append(textNode('p','选择事发服用于关联日志。封禁会在同一游戏的所有服生效，提交后无需审核。'));
            const editor=operationEditor(host,'新增全局封禁',[
                ['server','事发服','select',{required:true}],
                ['player','玩家 UID 或游戏账号','text',{required:true,maxLength:128}],
                ['days','封禁天数','number',{required:true,min:1,max:24855,step:1}],
                ['permanent','永久封禁','checkbox'],
                ['reason','封禁理由','textarea',{required:true,maxLength:1000}],
                evidenceField()
            ],async fields=>{
                const source=sources.find(s=>s.id===fields.server.value);
                const player=fields.player.value.trim(),description=fields.reason.value.trim();
                const seconds=fields.permanent.checked?null:fields.days.valueAsNumber*86400;
                if(!player||!description||!source)throw Error('请填写完整的封禁信息');
                const screenshots=readScreenshots(fields.file);
                const id=requestId;
                if(!await StationFeedback.decide('执行全局封禁',['提交后立即在以下范围生效。','目标　'+player,'范围　'+source.game_kind+' 全部服务器','期限　'+(seconds?seconds/86400+' 天':'永久'),'理由　'+description,'证据　'+screenshots.length+' 张'].join('\n')))return;
                if(id!==requestId||state.view!==view||host.hidden)return;
                const result=await api('/api/platform/global-bans',{serverId:source.id,player,description,seconds,screenshots,requestId:id});
                if(state.view!==view||state.active!=='review')return;
                set('status','已新增全局封禁，编号 '+result.ban);
                el('proposalStatus').value='';
                el('proposalQuery').value=player;
                await loadProposals();
            },'确认全局封禁');
            listChoices(editor.server,[['','请选择事发服'],...sources.map(s=>[s.id,s.name+' · '+s.game_kind])]);
            editor.permanent.onchange=()=>{editor.days.disabled=editor.permanent.checked;};
            editor.file.form.oninput=()=>{requestId=crypto.randomUUID();};
            setupEvidenceFiles(editor.file);
        }catch(error){host.hidden=true;button.setAttribute('aria-expanded','false');set('status',error.message);}
        finally{button.disabled=false;}
    };
}
async function loadProposals(){
    setupDirectBan();
    const version=++proposalQueryVersion;
    resetProposal();
    el('proposals').replaceChildren();
    if(!state.view.reviewer){set('proposals','查看提案需要审核权限。');return;}
    const query=new URLSearchParams({status:value('proposalStatus'),q:value('proposalQuery')});
    const rows=await api('/api/reviews?'+query);
    if(version!==proposalQueryVersion||state.active!=='review')return;
    tableAt('proposals',['玩家','时间','审核状态','当前处理人','申请理由','操作'],rows.map(row=>{
        const view=textNode('button',row.ban_id?'查看封禁':'查看提案');
        view.onclick=()=>openProposal(row).catch(error=>set('status',error.message));
        return [playerLabel(row.player,row.nickname),timeLabel(row.created),row.revoked?'已解除':banExpired(row)?'已到期':row.source_ban?proposalLabels[row.status]:'中心直接封禁',row.status==='Pending'?(row.handler||'待领取'):'—',row.description,view];
    }),'暂无提案。');
}
function renderProposalRecords(detail){
    const parse=data=>typeof data==='string'?JSON.parse(data):data;
    const events=parse(detail.game_log)||[];
    const snapshot=parse(detail.history_snapshot)||{};
    const history=snapshot.history||[];
    const prior=snapshot.proposals||[];
    const messages={
        node_offline:'来源节点离线，未能取得游戏日志。请核对人工证据。',timeout:'来源节点采集超时，请核对人工证据。',
        empty:'此时间段内没有该玩家的上报记录。',partial:'仅取得部分日志，请核对其他材料。',
        pending:'正在等待节点采集，稍后可重新打开提案查看。',not_collected:'此提案未采集日志。',
        reported_events:'已保存来源服上报的最近 '+events.length+' 条事件。',success:'来源节点已回传 '+events.length+' 条事件。'
    };
    set('proposalLogStatus',messages[detail.log_status]||'采集状态未知');
    el('proposalLogStatus').classList.toggle('notice',!['reported_events','success'].includes(detail.log_status));
    el('proposalEvents').replaceChildren();
    if(events.length)tableAt('proposalEvents',['发生时间','事件','参与者与地点'],events.map(event=>{
        const at=typeof event.at==='number'?event.at*1000:event.at;
        const description=event.player?timelineDetail(event):playerLabel(detail.player,detail.nickname);
        return [timeLabel(at),gameEventNames[event.kind]||event.kind,description];
    }));
    set('proposalHistoryTitle','提交时的处罚（'+history.length+'）与过往提案（'+prior.length+'）');
    tableAt('proposalHistory',['时间','来源服','处罚','原因','到期'],history.map(item=>[
        timeLabel(item.at),item.server_name||item.server_id,
        item.proposal_id?'全局封禁':item.ban_group_id?'组封禁':punishmentType(item),
        punishmentReason(item),item.revoked?'已撤销':item.expires?timeLabel(item.expires):'永久'
    ]),'提交时没有历史处罚。');
    tableAt('proposalPrior',['提交时间','来源服','当时状态'],prior.map(item=>[
        timeLabel(item.created),item.server_id,proposalLabels[item.status]||item.status
    ]),'此前没有全局封禁提案。');
    set('proposalAuditTitle','相关审计（'+detail.audit.length+'）');
    tableAt('proposalAudit',['编号','时间','操作人','操作','备注'],detail.audit.map(item=>[
        '#'+item.seq,timeLabel(item.at),item.actor_name||item.actor,auditOperation(item.operation),item.reason||'—'
    ]),'暂无相关审计。');
}
async function openProposal(row){
    resetProposal();
    selectedProposal=row;
    const path='/api/reviews/'+row.id;
    const detail=await api(path);
    if(selectedProposal!==row || state.active!=='review')return;
    selectedProposal=detail;
    const uid=playerUid(detail.player);
    set('proposalTitle',(detail.source_ban?'提案':'中心直接封禁')+' · '+playerLabel(uid,detail.nickname));
    el('proposalArchive').onclick=()=>openPlayerArchive(uid,el('proposalArchive'),{...directorySource(detail.game_kind),nickname:detail.nickname});
    const seconds=detail.suggested_seconds;
    const duration=seconds?[[86400,'天'],[3600,'小时'],[60,'分钟'],[1,'秒']].find(([unit])=>seconds%unit===0):null;
    describeList('proposalDetails',[['来源服',detail.server_name],['提交人',detail.submitter_name],['提交时间',timeLabel(detail.created)],
        [detail.source_ban?'建议时长':'封禁时长',duration?seconds/duration[0]+' '+duration[1]:'永久']]);
    describeList('proposalIdentifiers',[['来源服 ID',detail.server_id],['提交人 ID',detail.submitter],['提案 ID',detail.id],['全局封禁 ID',detail.ban_id||'尚未生效'],['本地封禁 ID',detail.source_ban||'中心直接添加']]);
    set('proposalStatement','申请理由　'+detail.description);
    set('proposalNote',detail.note?'补充说明　'+detail.note:'');
    renderProposalRecords(detail);
    el('decisionReason').value=detail.description;
    el('decisionUnit').value=duration?duration[0]:86400;
    el('decisionDays').value=duration?seconds/duration[0]:'';
    el('decisionCustom').value='';
    el('decisionComment').value='';
    const pending=detail.status==='Pending';
    const locked=pending&&detail.handler&&!detail.mine;
    el('claimCase').hidden=!pending||detail.own||!!locked;
    set('claimCase',detail.mine?'释放提案':'领取提案');
    set('caseHandler',!pending?'':detail.own?'本人提案，需其他审核员处理':detail.handler?
        detail.handler+' 处理中，领取有效至 '+timeLabel(detail.assigned_until):'可领取 30 分钟，避免重复处理');
    el('claimCase').onclick=async()=>{
        el('claimCase').disabled=true;
        try{
            await api(path+'/claim',{action:detail.mine?'release':'claim'});
            if(selectedProposal===detail)await openProposal(detail);
        }catch(error){set('status',error.message);}
        finally{el('claimCase').disabled=false;}
    };
    el('proposalDecision').hidden=!pending||detail.own||!!locked;
    el('proposalAppeal').hidden=el('revokeProposal').hidden=!detail.ban_id||!!detail.revoked||banExpired(detail);
    el('proposalAppeal').onclick=()=>showIntake(detail);
    set('proposalResult',[detail.final_reason!==detail.description?detail.final_reason:'',detail.ban_id?(detail.revoked?'已解除':banExpired(detail)?'已到期':detail.final_expires?'到期 '+timeLabel(detail.final_expires):'永久封禁'):'',
        detail.review_comment].filter(Boolean).join(' · '));
    set('proposalImageStatus',detail.evidence_removed_at?'截图已于 '+timeLabel(detail.evidence_removed_at)+' 清理，SHA-256 '+detail.evidence_hash:'正在加载截图…');
    el('proposalCase').hidden=false;
    el('proposalTitle').focus({preventScroll:true});
    el('proposalCase').scrollIntoView({block:'start'});
    if(detail.evidence_removed_at)return;
    await showEvidence(detail,0);
}
async function showEvidence(detail,index){
    const version=++evidenceRequest;
    const count=detail.evidence_count||1;
    const prev=el('prevEvidence'),next=el('nextEvidence');
    prev.hidden=next.hidden=count<=1;
    prev.disabled=index===0;
    next.disabled=index>=count-1;
    prev.onclick=()=>showEvidence(detail,index-1);
    next.onclick=()=>showEvidence(detail,index+1);
    if(evidenceUrl)URL.revokeObjectURL(evidenceUrl);
    evidenceUrl=null;
    el('proposalEvidence').hidden=true;
    el('proposalZoom').hidden=true;
    const number=(index+1)+' / '+count;
    set('proposalImageStatus',number+' · 正在加载…');
    try{
        const response=await fetch('/api/reviews/'+detail.id+'/evidence?index='+index,{headers:{'X-Station-Workspace':'1'},signal:AbortSignal.timeout(12000)});
        if(!response.ok)throw Error();
        const blob=await response.blob();
        if(version!==evidenceRequest||selectedProposal!==detail||state.active!=='review')return;
        evidenceUrl=URL.createObjectURL(blob);
        el('proposalEvidence').src=evidenceUrl;
        el('proposalZoom').hidden=false;
        el('proposalZoom').onclick=el('proposalEvidence').onclick=()=>previewEvidence([{name:'证据截图 '+number,src:evidenceUrl}],0);
        el('proposalEvidence').hidden=false;
        set('proposalImageStatus',number);
    }catch{
        if(version===evidenceRequest&&selectedProposal===detail)set('proposalImageStatus',number+' · 截图加载失败，请重新打开提案。');
    }
}
action('queryProposals',loadProposals);
for(const [id,decision] of [['approveProposal','approve'],['rejectProposal','reject']])
    action(id,async()=>{
        if(!selectedProposal)return;
        const amount=value('decisionDays');
        const seconds=decision==='approve'&&amount?Number(amount)*Number(value('decisionUnit')):null;
        if(seconds!==null && (!Number.isSafeInteger(seconds)||seconds<1||seconds>2147483647))throw Error('封禁期限无效');
        const duration=seconds?amount+' '+el('decisionUnit').selectedOptions[0].textContent:'永久';
        const player=playerLabel(selectedProposal.player,selectedProposal.nickname);
        if(!await StationFeedback.decide(decision==='approve'?'批准并封禁':'驳回提案',decision==='approve'?'确认对 '+player+' 执行全站封禁（'+duration+'）？':'确认驳回对 '+player+' 的提案？'))return;
        await api('/api/reviews/decision',{action:decision,proposalId:selectedProposal.id,
            original:value('decisionReason'),seconds,custom:value('decisionCustom'),reason:value('decisionComment')});
        await loadProposals();set('status','审核意见已记录');
    });

function banExpired(row){
    return !!row.final_expires && Date.parse(row.final_expires)<=Date.now();
}
action('revokeProposal',async()=>{
    const row=selectedProposal;
    if(!row?.ban_id)return;
    const reason=await StationFeedback.decide('解除封禁','解除 '+playerLabel(row.player,row.nickname)+' 的本条全局封禁。各服独立处罚仍会保留。请填写解封原因。','reason');
    if(reason===null)return;
    if(!reason.trim())throw Error('需填写解封原因，尚未解除封禁。');
    await api('/api/reviews/revoke',{banId:row.ban_id,reason:reason.trim()});
    await loadProposals();
    set('status','已解除本条全局封禁，各服将在同步后生效。');
});
