// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
function canSubmitAppeal(){return state.view.role==='owner'||state.view.role==='member'&&has('appeal.submit');}
function banDialog(title){
    const dialog=document.createElement('dialog');
    dialog.className='ban-dialog';
    dialog.setAttribute('aria-label',title);
    const bar=textNode('header',''),close=textNode('button','关闭');
    close.type='button';StationFeedback.protectDraft(dialog,close);
    if(title==='删除误判记录')dialog.classList.add('compact-task');
    bar.append(textNode('h2',title),close);
    const host=textNode('div',''),message=textNode('p','');
    message.setAttribute('role','alert');
    dialog.append(bar,host,message);
    el('console').append(dialog);
    dialog.onclose=()=>dialog.remove();
    dialog.showModal();
    return {dialog,host,message};
}
function removePenaltyButton(row,id,refresh){
    const button=operationButton('删除记录',async()=>{
        const {dialog,host}=banDialog('删除误判记录');
        const scope=row.branch_batch?'同一批次的所有分服副本':row.proposal_id||row.global?'该条全局封禁':row.ban_group_id||row.ban_group?'该条服务器组封禁':'仅此条处罚';
        host.append(textNode('strong',playerLabel(row.player,row.nickname)+' · '+timeLabel(row.at)),
            textNode('p',row.original),textNode('p',scope+'将从违规档案移除，同时解除对应处罚。独立处罚不受影响。审计和申诉历史保留。'));
        const fields=operationEditor(host,'',[['reason','误判原因','textarea',{required:true,maxLength:500}]],async f=>{
            const result=await call('admin/penalty-remove',{penaltyId:id,player:row.player,reason:f.reason.value.trim()});
            dialog.close();
            await refresh();
            set('status','已删除 '+result.removed+' 条记录，对应处罚将在同步后解除。');
        },'确认删除');
        fields.reason.form.querySelector('button').className='danger';
        fields.reason.focus();
    });
    button.className='remove-entry';return button;
}
function banScope(servers){
    const id=value('bansServer');
    return servers.filter(s=>s.id===id||'branch:'+s.branch_id===id);
}
function setupBanDesk(servers){
    const bar=el('banDesk');
    const limited=state.view.role==='member'&&!has('penalty.read');
    el('bansStatus').disabled=limited;
    if(limited)el('bansStatus').value='active';
    bar.replaceChildren(textNode('h2',limited?'可申诉的全局封禁':'封禁记录'));
    if(state.view.platform){
        bar.append(operationButton('新增全局封禁',async()=>{
            openScreen('review',true);
            if(el('directBanForm').hidden)el('directBanButton').click();
        }));
    }else if(has('proposal.submit')){
        bar.append(operationButton('提交全局封禁',()=>proposeBan(banScope(servers))));
    }
    if(bar.children.length>1)bar.lastChild.className='primary';
    if(canSubmitAppeal())bar.append(operationButton('封禁申诉',()=>ownerAppeals()));
    if(state.view.reviewer)bar.append(operationButton('申诉工单',()=>openScreen('appeals',true)));
    if(!state.view.reviewer&&!canSubmitAppeal())bar.append(operationButton('申诉方式',()=>{
        const {host}=banDialog('申诉方式');host.append(textNode('p',el('publicChannels').textContent),textNode('p','全局封禁可请服主代申诉，本服处罚请联系服主。'));
    }));
}
function banDeskActions(row,entry,status,revoke){
    const box=textNode('div','','record-actions');
    if(revoke)box.append(revoke);
    if(status==='有效'){
        if(row.proposal_id){
            if(canSubmitAppeal())box.append(operationButton('提交申诉',()=>ownerAppeals(row,entry)));
            if(state.view.reviewer)box.append(operationButton('登记申诉',()=>showIntake({...row,ban_id:entry.id,final_reason:row.original,final_expires:row.expires,created:entry.at})));
        }else if(!row.ban_group_id&&has('proposal.submit')){
            box.append(operationButton('提交全局封禁',()=>proposeBan([{id:entry.server,name:el('bansServer').selectedOptions[0].text}],{...row,...entry})));
        }
    }
    if(state.view.platform)box.append(removePenaltyButton({...row,at:entry.at},entry.id,communityRows));
    return box.childElementCount?box:'—';
}
async function proposeBan(servers,selected){
    const {dialog,host,message}=banDialog('提交全局封禁');
    const [line,server]=operationSearchField('source','事发服','select');
    listChoices(server,servers.map(s=>[s.id,s.name]));
    const body=textNode('div','');
    host.append(line,body);
    let revision=0,current=server.value,edited=false;
    body.addEventListener("input",()=>{edited=true;});
    async function load(){
        const seq=++revision,id=server.value;
        message.textContent='';
        body.replaceChildren(textNode('p','正在读取本服封禁…'));
        if(!id){body.replaceChildren(textNode('p','请先选择有权限的逻辑服。'));return;}
        try{
            const bans=selected?[selected]:await serverApi(id,'proposal-candidates');
            if(seq!==revision||!dialog.open)return;
            body.replaceChildren();
            if(!bans.length){
                body.append(textNode('p','需要一条有效的本服封禁。可切换事发服，或先在具体逻辑服新增本服封禁。'));
                return;
            }
            let requestId=crypto.randomUUID();
            const f=operationEditor(body,'',[
                ['ban','本服有效封禁','select',{required:true}],
                ['days','建议天数（留空为永久）','number',{min:1,max:24855}],
                ['description','申请说明','textarea',{required:true,maxLength:1000}],evidenceField()
            ],async fields=>{
                server.disabled=true;
                try{
                    await serverApi(id,'proposals',{requestId,localBanId:fields.ban.value,seconds:fields.days.value?fields.days.valueAsNumber*86400:null,
                        description:fields.description.value.trim(),screenshots:readScreenshots(fields.file)});
                    dialog.close();set('status','已提交中心审核。可在“规则与运维”中的全局提案查看进度。');
                }finally{server.disabled=false;}
            },'提交中心审核');
            listChoices(f.ban,bans.map(b=>[b.id,playerLabel(b.player,b.nickname)+' · '+timeLabel(b.at)]));
            f.file.form.oninput=()=>{requestId=crypto.randomUUID();};
            setupEvidenceFiles(f.file);
        }catch(e){if(seq===revision){body.replaceChildren();message.textContent=e.message;}}
    }
    server.onchange=async()=>{
        const next=server.value;
        if(edited){
            server.value=current;
            if(!await StationFeedback.decide('切换事发服','切换后将清除本服的申请说明和证据截图。','discard',server))return;
        }
        if(!dialog.open)return;
        current=server.value=next;edited=false;
        dialog.dispatchEvent(new Event('draftreset'));
        await load();
    };
    await load();
}
async function ownerAppeals(row,entry){
    const {dialog,host,message}=banDialog(row?'代玩家提交申诉':'封禁申诉');
    if(row){
        const requestId=crypto.randomUUID();
        host.append(textNode('strong',playerLabel(row.player,row.nickname)),textNode('p',row.original+' · '+timeLabel(entry.at)));
        const fields=operationEditor(host,'',[['body','申诉理由','textarea',{required:true,maxLength:2000}],evidenceField()],async f=>{
            await call('admin/ban-appeal',{requestId,penaltyId:entry.id,server:entry.server,body:f.body.value.trim(),...optionalAppealFiles(f.file)});
            dialog.close();set('status','已提交复核，请在“封禁申诉”查看处理结果。');
        },'提交申诉');
        setupEvidenceFiles(fields.file);
        return;
    }
    const scope=value('bansServer'),form=document.createElement('form'),results=textNode('div','');
    const [label,search]=operationSearchField('player','查找有效全局封禁','search',{maxLength:128,placeholder:'昵称或 UID'});
    form.className='appeal-search';form.append(label,textNode('button','查找'));
    let version=0;
    async function find(page){
        const seq=++version;
        results.replaceChildren(textNode('p','正在查询…'));
        try{
            const data=await communityGet('bans',{...(scope.startsWith('branch:')?{branch:scope.slice(7)}:{server:scope}),q:search.value.trim(),status:'active',global:1,page});
            if(!dialog.open||seq!==version)return;
            results.replaceChildren();
            for(const r of data.rows){
                const line=textNode('article','');
                line.append(textNode('strong',playerLabel(r.player,r.nickname)),textNode('small',timeLabel(r.at)+' · '+r.original),
                    operationButton('提交申诉',()=>{dialog.close();return ownerAppeals(r,r.records[0]);}));
                results.append(line);
            }
            if(!data.rows.length)results.append(textNode('p','当前范围内没有符合条件的有效全局封禁。'));
            if(page>0)results.append(operationButton('上一页',()=>find(page-1)));
            if(data.more)results.append(operationButton('下一页',()=>find(page+1)));
        }catch(e){if(seq===version)results.replaceChildren(textNode('p',e.message));}
    }
    form.onsubmit=e=>{e.preventDefault();find(0);};
    host.append(form,results,textNode('h3','玩家申诉联系方式'),textNode('p',el('publicChannels').textContent),
        textNode('p',location.origin+'/workspace.html?appeal=1'),textNode('h3','我提交的申诉'));
    find(0);
    try{
        const rows=await call('admin/ban-appeals');
        if(!rows.length)host.append(textNode('p','暂无申诉。'));
        for(const item of rows){
            const card=textNode('details','','ticket');
            card.append(ticketHead(item,item.player),ticketText('申诉内容',item.body));
            showAppealFiles(card,item);
            if(item.decision)card.append(textNode('p',item.decision));
            host.append(card);
        }
    }catch(e){message.textContent=e.message;}
}
