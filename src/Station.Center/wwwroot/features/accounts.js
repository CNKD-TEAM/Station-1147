// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
const accountList={page:0,selected:null,generation:0};
const accountChanges={
    rename:'编辑显示名称',enable:'启用账号',disable:'停用账号',signout:'注销全部登录会话',
    'password-reset':'重置密码',
    'grant-owner':'授予服主权限','revoke-owner':'收回服主权限',
    'grant-admin':'授予中心平台管理员','revoke-admin':'收回中心平台管理员',
    'grant-reviewer':'授予站点审核员','revoke-reviewer':'收回站点审核员'
};

function accountRoles(row){
    const names=[];
    if(row.platform)names.push('中心平台管理员');
    if(row.reviewer)names.push('站点审核员');
    if(row.owner_enabled||row.legacy_owner)names.push('服主');
    if(row.member_scopes||row.legacy_member)names.push('管理成员');
    if(!names.length)names.push('待授权');
    const list=document.createElement('div');
    list.className='account-roles';
    list.append(...names.map(name=>textNode('span',name,'tag')));
    return list;
}
function closeAccountControl(){
    if(el('accountDrawer').open)el('accountDrawer').close();
    accountList.selected=null;
    set('drawerMessage','');
    el('accountControl').hidden=true;
    el('accountResetPassword').value='';
    el('accountResetOtp').value='';
    clearAccountReset();
}
el('dismissDrawer').onclick=closeAccountControl;
el('accountDrawer').oncancel=event=>{event.preventDefault();closeAccountControl();};
function clearAccountReset(){
    el('accountResetResult').hidden=true;
    el('accountResetLink').value='';
    set('accountResetNotice','');
}
async function loadAccounts(page=0){
    const run=++accountList.generation;
    const query=new URLSearchParams({q:value('accountSearch'),role:value('accountRole'),status:value('accountState'),page});
    const result=await call('admin/accounts?'+query);
    if(run!==accountList.generation||state.active!=='accounts')return;
    accountList.page=result.page;
    tableAt('accountRows',['账号','角色','状态','会话','操作'],result.accounts.map(row=>{
        const button=textNode('button','管理');
        const own=row.id===result.currentAccount;
        button.onclick=()=>openAccount(row,own);
        const title=textNode('strong',row.name+(own?'（当前）':''));
        const identifier=textNode('small',row.email||row.id);
        const status=textNode('span',row.disabled_at?'已停用':'启用',row.disabled_at?'tag account-disabled':'tag online');
        const tools=textNode('div','','row-actions');
        tools.append(button);
        if(row.email&&!row.disabled_at)tools.append(operationButton('添加成员',()=>openStaffDialog(row.email)));
        if(!own&&row.email&&!row.disabled_at){
            const reset=textNode('button','重置密码','reset-shortcut');
            reset.onclick=()=>openAccount(row,false,'password-reset');
            tools.append(reset);
        }
        return [[title,identifier],accountRoles(row),status,row.email?String(row.sessions):'历史凭据',tools];
    }),'没有匹配的账号。');
    set('accountPageLabel','第 '+(result.page+1)+' 页');
    el('previousAccountPage').disabled=result.page===0;
    el('nextAccountPage').disabled=!result.hasMore;
}
function openAccount(row,own,initial='rename') {
    set('drawerMessage','');
    clearAccountReset();
    el('accountResetPassword').value='';
    el('accountResetOtp').value='';
    accountList.selected=row;
    set('accountSelectedName',row.name+(own?'（当前账号）':''));
    set('accountSelectedScope',(row.email||row.id)+(row.workspace?' · 归属 '+row.workspace:'')+
        (row.member_scopes?' · 获 '+row.member_scopes+' 个服主管理范围授权':''));
    const actions=['rename'];
    if(!own){
        actions.push(row.disabled_at?'enable':'disable');
        if(row.email){
            actions.push('signout',row.owner_enabled?'revoke-owner':'grant-owner');
            if(!row.disabled_at)actions.push('password-reset');
            if(row.platform||!row.disabled_at)actions.push(row.platform?'revoke-admin':'grant-admin');
            if(row.reviewer||!row.disabled_at)actions.push(row.reviewer?'revoke-reviewer':'grant-reviewer');
        }
    }
    options('accountAction',actions.map(key=>[key,accountChanges[key]]));
    el('accountAction').value=actions.includes(initial)?initial:'rename';
    el('accountActions').replaceChildren(...actions.map(key=>{
        const choice=textNode('button',accountChanges[key]);
        choice.type='button';
        choice.dataset.operation=key;
        choice.onclick=()=>{el('accountAction').value=key;toggleAccountRename();};
        return choice;
    }));
    el('accountControl').hidden=false;
    el('accountNewName').value=row.name;
    toggleAccountRename();
    el('accountDrawer').showModal();
    el('accountDrawer').scrollTop=0;
    el('accountActions').querySelector('[aria-pressed=true]')?.focus({preventScroll:true});
}
function toggleAccountRename(){
    const selected=value('accountAction');
    const rename=selected==='rename';
    set('drawerMessage','');
    for(const choice of el('accountActions').children)
        choice.setAttribute('aria-pressed',String(choice.dataset.operation===selected));
    const explanation={
        rename:'只修改显示名称，登录邮箱保持不变。',
        disable:'停用后该账号不能登录。请核对上方邮箱。',
        enable:'允许此账号重新登录。',
        signout:'所有已登录设备都需要重新验证。',
        'password-reset':'验证你本人的管理员凭据后，系统会生成一次性链接。'
    };
    set('accountConsequence',explanation[selected]||'将对该账号执行「'+accountChanges[selected]+'」。请核对权限范围。');
    const reset=value('accountAction')==='password-reset';
    el('accountRename').hidden=!rename;
    el('accountNewName').required=rename;
    el('accountResetFields').hidden=!reset;
    el('accountResetPassword').required=reset;
    if(!reset){el('accountResetPassword').value='';el('accountResetOtp').value='';}
    set('saveAccountAction',reset?'签发重置链接':'确认变更');
}
el('accountAction').addEventListener('change',toggleAccountRename);
action('accountFilters',async()=>{closeAccountControl();await loadAccounts();},true);
action('previousAccountPage',async()=>{closeAccountControl();await loadAccounts(accountList.page-1);});
action('nextAccountPage',async()=>{closeAccountControl();await loadAccounts(accountList.page+1);});
action('closeAccountControl',closeAccountControl);
action('dismissAccountReset',closeAccountControl);
action('copyAccountReset',async()=>{
    await navigator.clipboard.writeText(value('accountResetLink'));
    StationFeedback.toast('重置链接已复制');
});
action('accountControl',async()=>{
    const target=accountList.selected;
    if(!target)return;
    const operation=value('accountAction');
    if(operation==='password-reset'){
        const result=await call('admin/accounts/'+encodeURIComponent(target.id)+'/password-reset',{
            password:el('accountResetPassword').value,otp:value('accountResetOtp')
        });
        if(state.active!=='accounts'||accountList.selected!==target)return;
        el('accountResetPassword').value='';
        el('accountResetOtp').value='';
        el('accountControl').hidden=true;
        accountList.selected=null;
        el('accountResetLink').value=new URL(result.resetPath,location.origin).href;
        set('accountResetNotice','把链接私下交给 '+target.email+'。链接 '+result.expiresMinutes+' 分钟内有效，使用一次后失效。');
        el('accountResetResult').hidden=false;
        el('accountResetResult').scrollIntoView({block:'nearest'});
        return;
    }
    const impact={signout:'此账号需要在所有设备重新登录。',disable:'该用户将无法再使用此账号登录。',enable:'此账号将恢复登录权限。',
        'grant-admin':'该用户将能管理站点、账号和服务器。','revoke-admin':'该用户将失去中心平台管理员权限。'};
    if(operation!=='rename'&&!await StationFeedback.decide(accountChanges[operation],target.name+' · '+target.email+'\n'+(impact[operation]||'变更将影响此账号可用的功能和数据范围。')))return;
    if(accountList.selected!==target||state.active!=='accounts')return;
    await call('admin/accounts/'+encodeURIComponent(target.id),
        {action:operation,name:value('accountNewName')});
    closeAccountControl();
    await loadAccounts(accountList.page);
    set('status','账号变更已保存并写入审计。');
},true);
async function loadSessions(){
    const [rows,mfa]=await Promise.all([call('admin/sessions'),call('admin/mfa')]);
    if(state.active!=='sessions')return;
    showMfa(mfa);
    tableAt('sessionRows',['客户端','登录身份','登录时间','到期时间','管理'],rows.map(row=>[
        row.client_label||'未登记客户端',loginNames[row.role]||row.role,timeLabel(row.created_at),timeLabel(row.expires),
        row.current?'当前会话':operationButton('注销会话',async()=>{
            await call('admin/sessions/'+row.session_id+'/revoke',{});await loadSessions();
        },'注销这个设备的会话？')
    ]),'目前没有登录会话。');
}
function showMfa(mfa){
    const host=el('mfaControls');
    host.replaceChildren(textNode('p',mfa.enabled?'已启用身份验证器。请保留尚未使用的备用码。':
        mfa.available?'使用支持 TOTP 的身份验证器，每次登录需要动态码或一次性备用码。':'站点暂未启用两步验证服务。'));
    if(mfa.enabled){
        operationEditor(host,'关闭两步验证',[
            ['password','当前密码','password',{required:true,maxLength:128,autocomplete:'current-password'}],
            ['otp','动态码或备用码','text',{required:true,maxLength:40,autocomplete:'one-time-code'}]
        ],async fields=>{
            if(!await StationFeedback.decide('关闭两步验证','关闭后，登录此账号时将不再要求动态码。'))return;
            await call('admin/mfa/disable',{password:fields.password.value,otp:fields.otp.value});await loadSessions();
        },'关闭验证');
    }else if(mfa.available){
        operationEditor(host,'设置两步验证',[
            ['password','当前密码','password',{required:true,maxLength:128,autocomplete:'current-password'}]
        ],async fields=>{
            const setup=await call('admin/mfa/start',{password:fields.password.value});
            if(state.active!=='sessions')return;
            host.replaceChildren(textNode('p','在身份验证器中手动添加 '+setup.account+'，选择基于时间的 6 位动态码。设置密钥仅在这里显示。'),
                textNode('code',setup.key));
            operationEditor(host,'确认身份验证器',[
                ['otp','6 位动态码','text',{required:true,maxLength:6,autocomplete:'one-time-code',inputMode:'numeric'}]
            ],async controls=>{
                const result=await call('admin/mfa/confirm',{otp:controls.otp.value});
                await loadSessions();
                if(state.active!=='sessions')return;
                host.prepend(textNode('p','请立即保存这组一次性备用码。页面刷新后将无法再次查看。'),
                    textNode('pre',result.backupCodes.join('\n')));
            },'启用并生成备用码');
        },'生成设置密钥');
    }
}

