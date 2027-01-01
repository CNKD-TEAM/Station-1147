// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
// Always resolve the exact UID inside the current server or branch. Never infer
// an effective restriction from the filtered or paginated row that opened this view.
async function restrictionDetails(uid,scope,run){
    const {dialog,host,message}=banDialog('核对限制 · UID '+uid);
    const summary=textNode('p','正在查询当前可见的记录…');
    const list=textNode('div','');
    const previous=operationButton('上一页',()=>load(page-1));
    const next=operationButton('下一页',()=>load(page+1));
    const refresh=operationButton('重新核对',()=>load(0));
    let page=0,sequence=0;
    host.append(summary,list,previous,next,refresh);
    function section(row){
        const scopeName=row.proposal_id?'全局封禁':row.ban_group_id?'服务器组封禁':row.native_ban?'游戏内封禁 · 分服组':row.branch_batch?'分服组封禁':row.coop_batch?'合作组封禁':'本服封禁';
        const status=({revoked:'中心已解除',expired:'已到期',active:'有效'})[row.state]||'待核对';
        const line=textNode('section','','restriction-entry');
        const batch=String(row.proposal_id||row.branch_batch||row.coop_batch||row.id).slice(0,8);
        line.append(textNode('strong',scopeName+' · '+status),textNode('p',row.original),
            textNode('small',row.affected.join('、')+' · '+timeLabel(row.at)+' · 批次 '+batch));
        if(status==='有效')line.append(textNode('p',row.expires?'到期 '+timeLabel(row.expires):'永久'));
        if(row.revoked){
            line.append(textNode('p','中心解除时间 '+timeLabel(row.revoked)));
            if(row.native_ban){
                line.append(textNode('p',nativeReleaseLabels[row.native_release]||'来源服尚未确认'));
                if(row.release_confirmed)line.append(textNode('small','回执时间 '+timeLabel(row.release_confirmed)));
            }
        }
        if(row.native_release==='failed'&&row.source_id&&row.release_attempt&&(state.view.platform||state.view.role==='owner')){
            line.append(operationButton('核对后重试',async()=>{
                const reason=await StationFeedback.decide('重试原生解封','确认已在来源服核对文件可写，并排除人工修改。只重试当前批次的匹配记录。','reason');
                if(!reason?.trim()||!dialog.open||run!==communityRun)return;
                try{
                    await communityPost('ban.retry',row.source_id,{penaltyId:row.branch_batch,attempt:row.release_attempt,reason:reason.trim()});
                    await load(0);
                }catch(error){message.textContent=error.message;}
            }));
        }
        if(row.proposal_id&&status==='有效'){
            if(canSubmitAppeal())line.append(operationButton('代为申诉',()=>ownerAppeals(row,row.records[0])));
            else if(state.view.reviewer)line.append(operationButton('登记申诉',()=>showIntake({...row,ban_id:row.id,final_reason:row.original,final_expires:row.expires,created:row.at})));
            else line.append(textNode('p','请联系所在服服主或中心复核人。'));
        }
        return line;
    }
    async function load(index){
        const token=++sequence;
        previous.disabled=next.disabled=refresh.disabled=true;
        message.textContent='';
        try{
            const history=await communityGet('bans',{...scope,uid,page:index});
            if(!dialog.open||token!==sequence)return;
            if(run!==communityRun){dialog.close();return;}
            page=index;
            if(index&&!history.rows.length)return load(0);
            const count=history.rows[0]?.active_count;
            summary.textContent=count?'当前可见的有效限制有 '+count+' 条，已排在最前。':'在当前可见范围内未查到其他有效限制。';
            list.replaceChildren(...history.rows.map(section));
            previous.disabled=page===0;next.disabled=!history.more;
            previous.hidden=next.hidden=page===0&&!history.more;
        }catch(error){
            summary.textContent='未能确认限制状态，请重新核对。';list.replaceChildren();message.textContent=error.message;
        }finally{if(token===sequence)refresh.disabled=false;}
    }
    await load(0);
}
