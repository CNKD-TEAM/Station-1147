// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
const auditOperation=operation=>({'account.password.reset':'重设密码','account.recovery.issue':'签发恢复凭据',
    'translation.retry':'补译处罚理由','translation.done':'自动翻译完成','translation.failed':'自动翻译失败',
    'translation.skipped':'无需翻译','translation.manual':'手动翻译','translation.configure':'更新翻译配置','translation.verified':'翻译试验通过',
    'global.direct':'中心直接封禁','evidence.upload':'上传截图','evidence.expire':'截图到期清理','proposal.submit':'提交提案','proposal.approve':'审核通过',
    'proposal.reject':'驳回提案','proposal.logs.failed':'日志采集失败','proposal.logs':'采集游戏日志','global.revoke':'解除全局封禁',
    'site.settings.update':'调整站点设置','account.disable':'停用账号','account.enable':'启用账号','account.rename':'修改账号名称',
    'workspace.server.enroll':'接入游戏服','workspace.server.rename':'修改逻辑服名称','global.settings':'修改全局治理设置',
    'alert.acknowledge':'确认告警','alert.reopen':'恢复告警待处理'}[operation]||operation);
let auditNext=null;
let auditRequest=0;
let auditWorkspace=null;
function auditFilters(){
    const filters={server:value('auditServer'),kind:value('auditOperation'),actor:value('auditActor'),player:value('auditTarget')};
    if(auditWorkspace)filters.workspace=auditWorkspace.id;
    for(const [key,id] of [['from','auditFrom'],['to','auditTo']])if(value(id))filters[key]=new Date(value(id)).toISOString();
    return filters;
}
async function openAudit(){
    const model=state.view;
    const all=model.platform||model.reviewer;
    const servers=all?(auditWorkspace?auditWorkspace.servers:await call('admin/audit/servers')):model.servers;
    if(state.active!=='siteAudit')return;
    el('auditWorkspaceFilter').hidden=!auditWorkspace;
    set('auditWorkspaceName',auditWorkspace?auditWorkspace.name+' · 空间审计':'');
    options('auditServer',[...(all?[['',auditWorkspace?'空间内全部逻辑服':'全站']]:model.workspace?.owns?[['','本管理范围']]:[]),...servers.map(server=>[server.id,server.name])]);
    if(auditWorkspace&&!servers.some(server=>server.id===value('auditServer')))el('auditServer').value='';
    await loadAudit();
}
async function loadAudit(before){
    const version=++auditRequest;
    const filters=auditFilters();
    if(before)filters.before=String(before);
    const data=await call('admin/audit?'+new URLSearchParams(filters));
    if(state.active!=='siteAudit'||version!==auditRequest)return;
    auditNext=data.next;
    el('auditDetail').hidden=true;
    el('auditExport').hidden=!!auditWorkspace||!filters.server||!(state.view.platform||has('audit.export'));
    el('auditFirst').disabled=!before;
    el('auditNext').disabled=!auditNext;
    tableAt('auditRows',['时间','操作人','操作','逻辑服与目标','详情'],data.rows.map(row=>{
        const button=textNode('button','详情');
        button.onclick=()=>showAuditDetail(row);
        return [timeLabel(row.at),row.actor_name||row.actor,auditOperation(row.operation),
            [textNode('strong',row.server_name||'站点'),textNode('small',playerLabel(row.target,row.nickname)||'—')],button];
    }),'没有符合条件的操作记录。');
}
function showAuditDetail(row){
    el('auditDetail').hidden=false;
    set('auditDetailTitle',auditOperation(row.operation)+' · #'+row.seq);
    describeList('auditMetadata',[
        ['操作时间',timeLabel(row.at)],['操作者',row.actor_name||row.actor],['操作人 ID',row.actor],['身份',row.role],
        ['目标逻辑服',row.server_name||row.server_id||'站点'],['关联目标',playerLabel(row.target,row.nickname)],['来源 IP',row.ip],['业务备注',row.reason||'—']
    ]);
    const format=value=>{if(value==null)return '—';try{return JSON.stringify(typeof value==='string'?JSON.parse(value):value,null,2);}catch{return String(value);}};
    set('auditSnapshots','变更前\n'+format(row.before_data)+'\n\n变更后\n'+format(row.after_data));
}
action('auditFilters',()=>loadAudit(),true);
action('clearAuditWorkspace',async()=>{auditWorkspace=null;el('auditServer').value='';await openAudit();});
el('auditFilters').addEventListener('reset',()=>setTimeout(()=>loadAudit().catch(error=>set('status',error.message)),0));
action('auditFirst',()=>loadAudit());
action('auditNext',()=>loadAudit(auditNext));
action('auditExport',async()=>{
    const filters=auditFilters();
    if(!filters.server)return;
    const response=await fetch('/workspace/admin/audit/export?'+new URLSearchParams(filters),{headers:{'X-Station-Workspace':'1'}});
    if(!response.ok)throw Error((await response.json().catch(()=>null))?.error||'导出审计失败');
    const data=await response.arrayBuffer();
    const sha=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',data)),b=>b.toString(16).padStart(2,'0')).join('');
    if(response.headers.get('X-Content-SHA256')?.toLowerCase()!==sha)throw Error('审计文件校验失败');
    const name='station-audit-'+filters.server+'.json';
    downloadBlob(new Blob([data],{type:'application/json'}),name);
    downloadBlob(new Blob([sha+'  '+name+'\n'],{type:'text/plain'}),name+'.sha256');
    set('status','审计文件与 SHA-256 校验下载已开始');
});
const alertNames={node_offline:'节点失联',game_stale:'插件心跳异常',restart_limit:'重启频率过高',supervisor_error:'进程守护异常',
    stop_requires_operator:'停服需要人工处理',untracked_process:'发现未接管的进程',error:'插件更新失败',
    invalid_signature:'插件签名被拒绝',auto_rolled_back:'插件已自动回滚',no_backup:'缺少回滚备份',
    login_failures:'连续登录失败',ban_activity:'短时高频封禁'};
let alertItems=[],alertLoad=0;
let alertView;
async function loadAlerts(){
    const request=++alertLoad,view=state.view;
    if(alertView!==view){
        alertItems=[];
        set('alertRows','正在加载告警…');
        set('alertTotals','');
        set('alertHelp','');
    }
    const rows=await call('admin/alerts');
    if(state.active!=='alerts'||view!==state.view||request!==alertLoad)return;
    alertView=view;
    alertItems=rows;
    options('alertKind',[['','全部来源'],['node','节点与进程'],['release','插件更新'],...(view.platform?[['security','站点安全']]:[])]);
    const confirmed=rows.filter(row=>row.acknowledged_at).length;
    set('alertTotals','待处理 '+(rows.length-confirmed)+' · 已确认 '+confirmed);
    set('alertHelp',view.platform||view.workspace?.owns
        ?'确认会记录处理人。故障恢复后退出列表，再次发生时回到待处理。'
        :'此处显示有审计权限的逻辑服告警。服主和中心管理员可以确认。');
    renderAlerts();
}
function openAlertSource(row){
    if(!row.server_id){
        auditWorkspace=null;
        for(const id of ['auditServer','auditOperation','auditActor','auditTarget','auditFrom','auditTo'])el(id).value='';
        el('auditOperation').value=row.code==='login_failures'?'account.login.failed':'';
        openScreen('siteAudit');
        return;
    }
    if(state.view.platform){diagnoseServer(row.server_id);return;}
    selectedInstance=row.server_id;
    el('serverSearch').value=row.server_id;
    renderServerDirectory();
    openScreen('servers');
}
function renderAlerts(){
    if(alertView!==state.view)return;
    const filter=value('alertKind'),status=value('alertState'),needle=value('alertSearch').trim().toLowerCase();
    const mayHandle=state.view.platform||state.view.workspace?.owns;
    const visible=alertItems.filter(row=>(!status||status===(row.acknowledged_at?'seen':'pending'))&&
        (!filter||row.category===filter)&&(!needle||[alertNames[row.code],row.subject,row.server_id].some(field=>field?.toLowerCase().includes(needle))));
    tableAt('alertRows',['告警','对象','最近时间','次数','处理状态','操作'],visible.map(row=>[
        alertNames[row.code]||row.code,row.subject,timeLabel(row.seen),row.occurrences,
        row.acknowledged_at?[textNode('span','已确认','tag online'),textNode('small',row.acknowledged_by+' · '+timeLabel(row.acknowledged_at))]
            :textNode('span','待处理','tag'),
        [operationButton(row.server_id?'查看节点':'查看审计',()=>openAlertSource(row)),...(mayHandle?[operationButton(
            row.acknowledged_at?'恢复待处理':'确认告警',async()=>{
                const action=row.acknowledged_at?'reopen':'acknowledge';
                try{await call('admin/alerts/'+row.alert_key+'/acknowledgment',{action,occurrence:row.occurrence});}
                finally{await loadAlerts();}
            })]:[])]
    ]),'目前没有符合条件的告警。');
}
el('alertKind').addEventListener('change',renderAlerts);
el('alertState').addEventListener('change',renderAlerts);
el('alertSearch').addEventListener('input',renderAlerts);

