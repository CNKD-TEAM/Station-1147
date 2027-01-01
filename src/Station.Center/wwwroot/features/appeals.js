// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
function optionalAppealFiles(input){
    const selection=evidenceSelections.get(input);
    if(!selection.busy&&!selection.items.length)return {};
    return {screenshots:readScreenshots(input)};
}
function showAppealFiles(card,row){
    if(!row.image_count)return;
    const block=textNode('div','','evidence-bar ticket-images');
    const items=Array.from({length:row.image_count},(_,i)=>({name:'申诉截图 '+(i+1)}));
    const caption=textNode('small','点击缩略图查看原图');
    const buttons=items.map((item,i)=>{
        const btn=evidenceButton(String(i+1),async()=>{
            if(!item.src)await read(i);
            if(item.src)previewEvidence(items.filter(x=>x.src),items.filter(x=>x.src).indexOf(item));
        });
        btn.setAttribute('aria-label','查看'+item.name);
        block.append(btn);
        return btn;
    });
    async function read(i){
        const btn=buttons[i],item=items[i];
        if(item.src||btn.disabled)return;
        btn.disabled=true;
        try{
            const file=await call('admin/appeal-image/'+row.id+'/'+i);
            if(!card.isConnected)return;
            item.src='data:'+file.mime+';base64,'+file.image;
            const img=new Image();
            img.alt=item.name;img.src=item.src;img.decoding='async';
            btn.replaceChildren(img);
        }catch(error){btn.textContent='重试';caption.textContent=error.message;}
        finally{btn.disabled=false;}
    }
    async function load(){
        for(let i=0;i<items.length;i++){
            if(!card.isConnected||!card.open)break;
            await read(i);
        }
    }
    card.addEventListener('toggle',load);
    card.append(textNode('h3','申诉截图 · '+items.length),block,caption);
}
function ticketHead(row,player){
    const summary=document.createElement('summary');
    const info=textNode('span','','ticket-person');
    const hours=Math.max(0,Math.floor((Date.now()-Date.parse(row.created))/3600000));
    const age=row.status==='pending'?' · '+(hours?'已等 '+hours+' 小时':'不足 1 小时'):'';
    info.append(textNode('strong',player),textNode('small',(row.source||'申诉')+'　'+timeLabel(row.created)+age));
    const status=row.status!=='pending'?(row.outcome==='revoke'?'已解封':'已处理'):row.conflicted?'需他人复核':'待复核';
    summary.append(info,textNode('small',row.image_count?row.image_count+' 张截图':'','image-count'),textNode('span',status,'ticket-state'));
    return summary;
}
function ticketText(label,value){
    const line=textNode('div','','ticket-line');
    line.append(textNode('small',label),textNode('span',value||'—'));
    return line;
}
let appealVersion=0, appealQueue=[], appealTab='pending', intakeRevision=0, pendingIntake;
function filterTickets(){
    const query=value('ticketSearch').toLowerCase().trim();
    const tickets=Array.from(el('appealRows').querySelectorAll('.ticket'));
    let total=0,visible=0;
    for(const card of tickets){
        const selected=card.dataset.tab===appealTab;
        if(selected)total++;
        card.hidden=!selected||!card.dataset.key.includes(query);
        if(!card.hidden)visible++;
    }
    for(const [id,tab,title] of [['appealPending','pending','待复核'],['appealOther','other','需他人复核'],['appealClosed','closed','已处理']]){
        set(id,title+' '+tickets.filter(card=>card.dataset.tab===tab).length);
        el(id).setAttribute('aria-pressed',String(appealTab===tab));
        el(id).onclick=()=>{appealTab=tab;filterTickets();};
    }
    el('ticketNoMatch').hidden=visible>0;
    set('ticketNoMatch',total?'没有匹配的工单，请尝试其他关键词。':'此分类暂无工单。');
}
async function loadAppeals(){
    el('newAppeal').hidden=!state.view.reviewer;
    const revision=++appealVersion;
    const rows=await api('/api/appeals');
    if(revision!==appealVersion||state.active!=='appeals')return;
    appealQueue=rows;
    el('ticketSearch').oninput=filterTickets;
    renderAppeals();
}
function renderAppeals(){
    const cards=appealQueue.map(row=>{
        const card=document.createElement('details');
        card.dataset.tab=row.status!=='pending'?'closed':row.conflicted?'other':'pending';
        card.dataset.key=[row.player,row.nickname,row.source,row.intake_name,row.body,row.original,row.handler_name,row.decision].join(' ').toLowerCase();
        card.className='ticket';
        const player=playerLabel(row.player,row.nickname);
        const scope=row.proposal_id?'全局封禁':'本服处罚';
        const duration=row.expires?'至 '+timeLabel(row.expires):'永久';
        card.append(ticketHead(row,player),ticketText('处罚范围',scope+' · '+duration),ticketText('登记人',row.intake_name||'历史记录'),
            ticketText('原处罚',row.original+(row.revoked?'（已解除）':'')),ticketText('申诉内容',row.body));
        const channels=window.StationAppeal?.channels?.()||[];
        if(channels.length)card.append(ticketText('申诉渠道',channels.join('　·　')));
        const uid=row.player.split('@')[0];
        if(row.server_id&&/^\d{1,32}$/.test(uid)&&canOpen('bans')){
            card.append(operationButton('核对本服其余限制',()=>restrictionDetails(uid,{server:row.server_id},communityRun)));
        }
        showAppealFiles(card,row);
        if(row.status!=='pending'){
            card.append(textNode('p',(row.outcome==='revoke'?'已解除全局封禁':'未变更处罚')+' · '+(row.handler_name||'历史记录')+' · '+timeLabel(row.handled_at)),textNode('p',row.decision||''));
        }else if(row.conflicted){
            card.append(textNode('p','登记人和原案审核人需回避，请交由其他审核员复核。','recusal'));
        }else{
            const outcome=document.createElement('select');
            outcome.setAttribute('aria-label','处理结果');
            outcome.add(new Option('关闭工单，不变更处罚','uphold'));
            if(row.proposal_id&&!row.revoked)outcome.add(new Option('改判并解除本条全局封禁','revoke'));
            const label=textNode('label','复核意见');
            const decision=document.createElement('textarea');
            decision.maxLength=2000;
            label.append(decision);
            const save=textNode('button','提交复核结果','primary');
            const warning=textNode('span','','resolution-error');
            warning.setAttribute('role','alert');
            decision.oninput=()=>{warning.textContent='';decision.removeAttribute('aria-invalid');};
            outcome.onchange=()=>{save.textContent=outcome.value==='revoke'?'复核并解封':'提交复核结果';};
            save.onclick=async()=>{
                if(!decision.value.trim()){decision.setAttribute('aria-invalid','true');warning.textContent='请填写复核意见';decision.focus();return;}
                if(outcome.value==='revoke'&&!await StationFeedback.decide('解除全局封禁','确认解除 '+player+' 的本条全局封禁？各服独立处罚仍会保留。'))return;
                save.disabled=true;
                try{
                    await api('/api/appeals/decision',{appealId:row.id,reason:decision.value,outcome:outcome.value});
                    await loadAppeals();
                    set('status','已记录复核结果，请通过原渠道回复玩家。');
                }catch(error){warning.textContent=error.message;save.disabled=false;}
            };
            const tools=textNode('div','','ticket-resolution');
            tools.append(outcome,label,save,warning);card.append(tools);
        }
        return card;
    });
    el('appealRows').replaceChildren(...cards);
    filterTickets();
}
function intakeOptions(rows){
    const select=el('intakePenalty');
    select.replaceChildren(new Option(rows.length?'请选择对应的全局封禁':'未找到有效的全局封禁',''));
    for(const row of rows)select.add(new Option(playerLabel(row.player,row.nickname)+' · '+timeLabel(row.created),row.ban_id));
    if(rows.length===1)select.selectedIndex=1;
    select.onchange=()=>{
        const row=rows.find(r=>r.ban_id===select.value);
        set('intakePreview',row?(row.final_reason||row.description)+' · '+(row.final_expires?'到期 '+timeLabel(row.final_expires):'永久封禁'):'');
    };
    select.onchange();
}
async function findAppealBan(){
    const revision=++intakeRevision;
    el('intakePenalty').replaceChildren(new Option('查询中…',''));
    set('intakePreview','');
    set('intakeNotice','');
    try{
        const rows=await api('/api/reviews?activeBan=1&q='+encodeURIComponent(value('appealSearch')));
        if(revision===intakeRevision)intakeOptions(rows);
    }catch(error){
        if(revision===intakeRevision){intakeOptions([]);set('intakeNotice',error.message);}
    }
}
function showIntake(row){
    intakeRevision++;
    el('appealIntake').reset();
    const [label,input]=operationSearchField(...evidenceField());
    input.id='intakeFiles';
    el('intakeAttachments').replaceChildren(label);
    setupEvidenceFiles(input);
    input.oninput=()=>{pendingIntake=null;};
    el('appealLookup').reset();
    el('appealLookup').hidden=!!row;
    set('intakeNotice','');
    if(row)intakeOptions([row]);else findAppealBan();
    el('intakePenalty').disabled=!!row;
    el('appealDialog').showModal();
    el(row?'intakeSource':'appealSearch').focus();
}
el('newAppeal').onclick=()=>showIntake();
StationFeedback.protectDraft(el('appealDialog'),el('cancelIntake'));
el('appealDialog').onclose=()=>{intakeRevision++;el('intakeAttachments').replaceChildren();pendingIntake=null;};
el('appealLookup').onsubmit=e=>{e.preventDefault();findAppealBan();};
el('appealSearch').oninput=()=>{
    intakeRevision++;
    el('intakePenalty').replaceChildren(new Option('请点击查询',''));
    set('intakePreview','');
};
action('appealIntake',async()=>{
    const details={penaltyId:value('intakePenalty'),source:value('intakeSource'),body:value('intakeBody')};
    if(!details.penaltyId||!details.source||!details.body){set('intakeNotice','请先选定封禁，填写来源渠道和申诉内容。');return;}
    const key=JSON.stringify(details);
    if(pendingIntake?.key!==key)pendingIntake={key,id:crypto.randomUUID()};
    try{await api('/api/appeals',{...details,...optionalAppealFiles(el('intakeFiles')),requestId:pendingIntake.id});}
    catch(error){set('intakeNotice',error.message);return;}
    pendingIntake=null;
    el('appealDialog').close();
    appealTab='other';
    if(state.active==='appeals')await loadAppeals();
    set('status','申诉已登记，等待其他审核员复核。');
},true);
