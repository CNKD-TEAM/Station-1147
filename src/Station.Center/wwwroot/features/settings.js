// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
const siteOptions={
    siteName:'string',siteDescription:'string',loginAnnouncement:'string',supportEmail:'string',rulesUrl:'string',privacyUrl:'string',
    ownerRegistration:'boolean',memberRegistration:'boolean',passwordMinimum:'number',sessionHours:'number',platformMfa:'boolean',
    codeMinutes:'number',codeCooldownSeconds:'number',codeAttempts:'number',
    capLogin:'boolean',capSendCode:'boolean',capSignup:'boolean',
    maintenance:'boolean',maintenanceMessage:'string',nodeOfflineSeconds:'number',alertLoginFailures:'number',alertBanActions:'number',
    evidenceRetentionDays:'number'
};
let siteSettingsRevision,settingsGeneration=0;
let siteTab='general';
const settingHints={
    general:'登录页展示的站点名称、公告与公开联系方式。',
    access:'控制账号注册、密码规则、会话时长和管理员验证。',
    checks:'确认 Cap 和邮件连接，调整校验与重试限制。',
    operations:'维护期间的登录策略、节点心跳阈值和告警条件。'
};
const settingsDrafts=new Map();
const contactFields=['维权群','QQ','微信','邮箱','网址','Telegram','Discord','其他'].map(name=>{
    const field=document.createElement('input');
    field.maxLength=300;
    field.autocomplete='off';
    const label=textNode('label',name);
    label.append(field);
    el('appealContacts').append(label);
    return {name,field};
});
function publicContacts(){
    return contactFields.filter(({field})=>field.value.trim()).map(({name,field})=>
        (name==='其他'?'':name+' ')+field.value.trim()).join('\n');
}
function showContactPreview(){
    const channel=publicContacts();
    set('contactSummary','预览申诉提示 · '+channel.length+' / 300 字符');
    set('contactPreview',channel||'请联系站点中心申请复核，服主无权解除全局封禁');
}
function loadContacts(raw){
    for(const {field} of contactFields)field.value='';
    for(const line of (raw||'').split('\n')){
        if(!line.trim()||line.trim()==='中心玩家申诉工单')continue;
        const item=contactFields.find(({name,field})=>!field.value&&name!=='其他'&&line.startsWith(name+' '));
        if(item)item.field.value=line.slice(item.name.length+1);
        else{
            const other=contactFields.at(-1).field;
            other.value=[other.value,line].filter(Boolean).join(' ');
        }
    }
    showContactPreview();
}
function readDraft(form){
    return [...form.querySelectorAll('input,textarea,select')].map(field=>[field,field.type==='checkbox'?field.checked:field.value]);
}
function changedFields(form){
    return (settingsDrafts.get(form)||[]).filter(([field,old])=>(field.type==='checkbox'?field.checked:field.value)!==old);
}
function paintDraft(form){
    const changes=changedFields(form);
    const general=form.id==='siteForm';
    if(!general)showContactPreview();
    set(general?'policyDirty':'governanceDirty',changes.length?'有 '+changes.length+' 项未保存':'已与中心同步');
    el(general?'undoPolicy':'undoGovernance').disabled=!changes.length;
    if(general)for(const tab of el('siteTabs').children){
        const changed=changes.some(([field])=>field.closest('[data-site-panel]')?.dataset.sitePanel===tab.dataset.siteTab);
        tab.classList.toggle('edited',changed);
    }
    form.classList.toggle('modified',changes.length>0);
}
function rememberSettings(form){
    settingsDrafts.set(form,readDraft(form));
    paintDraft(form);
}
async function allowSettingsLeave(){
    if(state.active!=='siteSettings'||![...settingsDrafts.keys()].some(f=>changedFields(f).length))return true;
    if(!await StationFeedback.decide('放弃修改','离开后将丢失尚未保存的站点设置。','discard'))return false;
    settingsDrafts.clear();
    return true;
}
for(const [id,undo] of [['siteForm','undoPolicy'],['governanceForm','undoGovernance']]){
    const form=el(id);
    form.addEventListener('input',()=>paintDraft(form));
    form.addEventListener('change',()=>paintDraft(form));
    form.addEventListener('invalid',event=>{
        const panel=event.target.closest('[data-site-panel]');
        if(panel)showSiteTab(panel.dataset.sitePanel);
    },true);
    el(undo).onclick=()=>{
        for(const [field,saved] of settingsDrafts.get(form)||[]){
            if(field.type==='checkbox')field.checked=saved;else field.value=saved;
        }
        paintDraft(form);
    };
}
window.addEventListener('beforeunload',event=>{
    if(state.active==='siteSettings'&&[...settingsDrafts.keys()].some(f=>changedFields(f).length)){
        event.preventDefault();event.returnValue=true;
    }
});
const siteField=name=>el('setting'+name[0].toUpperCase()+name.slice(1));
function showSiteTab(tab){
    const previous=siteTab==='governance'?el('governanceForm'):el('siteForm');
    if((siteTab==='governance')!==(tab==='governance')&&changedFields(previous).length){
        set('status','请先保存或还原当前改动，再切换到独立配置。');
        return;
    }
    siteTab=tab;
    set('settingHeading',el('siteTabs').querySelector('[data-site-tab="'+tab+'"]').textContent);
    set('settingSummary',settingHints[tab]||'');
    el('siteForm').hidden=tab==='governance';
    el('governanceForm').hidden=tab!=='governance';
    for(const button of el('siteTabs').children)button.toggleAttribute('aria-current',button.dataset.siteTab===tab);
    for(const panel of document.querySelectorAll('[data-site-panel]'))panel.hidden=panel.dataset.sitePanel!==tab;
}
for(const button of el('siteTabs').children)button.onclick=()=>showSiteTab(button.dataset.siteTab);
async function loadSiteSettings(){
    const current=++settingsGeneration;
    const data=await call('admin/site-settings');
    if(current!==settingsGeneration)return;
    if(state.active!=='siteSettings')return;
    siteSettingsRevision=data.revision;
    for(const [name,type] of Object.entries(siteOptions)){
        const field=siteField(name);
        if(type==='boolean')field.checked=data.policy[name];
        else field.value=data.policy[name];
    }
    el('settingPermanent').value=data.governance.permanent;
    el('settingTemporary').value=data.governance.temporary;
    loadContacts(data.governance.appeal_group);
    const i=data.integrations;
    set('capIntegration',i.captcha?'已配置 '+i.capEndpoint:'Cap 发放服务尚未配置');
    set('mailIntegration',i.mail?'发件地址 '+i.mailFrom:'发件服务尚未配置');
    el('checkMail').disabled=!i.mail;
    set('deploymentIntegration',(i.publicOrigin?'节点接入地址 '+i.publicOrigin:'节点接入地址尚未配置')+
        ' · '+(i.bundles?'可生成节点部署包':'节点发布目录尚未配置'));
    rememberSettings(el('siteForm'));rememberSettings(el('governanceForm'));
    showSiteTab(siteTab);
}
action('siteForm',async()=>{
    const policy=Object.fromEntries(Object.entries(siteOptions).map(([name,type])=>{
        const field=siteField(name);
        return [name,type==='boolean'?field.checked:type==='number'?Number(field.value):field.value.trim()];
    }));
    const saved=await call('admin/site-settings',{revision:siteSettingsRevision,policy});
    rememberSettings(el('siteForm'));
    if(saved.reauthenticate){location.replace('/workspace.html?login=platform');return;}
    await Promise.all([loadSiteSettings(),refreshSiteProfile()]);
    set('status','站点设置已保存并生效。');
},true);
action('governanceForm',async()=>{
    if(publicContacts().length>300)throw Error('公开联系方式合计最多 300 个字符，请缩短后再保存。');
    await api('/api/reviews/settings',{permanent:value('settingPermanent'),temporary:value('settingTemporary'),
        appealGroup:publicContacts()});
    await loadSiteSettings();
    set('status','全局治理设置已保存。');
},true);
action('checkMail',async()=>{
    await call('admin/site-settings/check-mail',{});
    set('status','发信连接及认证成功。');
});
