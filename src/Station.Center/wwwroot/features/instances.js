// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
let selectedInstance;
let offerModel,offerView,checkingOffers=false,submittingOffer=false;
function renderOwnerOffers(){
    const model=offerView===state.view?offerModel:null;
    const rows=new Map((model?.rows||[]).map(r=>[r.id,r]));
    function fill(container,id){
        if(!container)return;
        const row=rows.get(id);
        const key=JSON.stringify([id,row?.offer,row?.plugin_job,row?.plugin_version,row?.plugin_target,row?.plugin_verified,model?.plugin.digest,row?.revision,row?.credential_revision,model?.actor]);
        if(container.dataset.offer===key)return;
        container.dataset.offer=key;
        container.replaceChildren();
        if(!row)return;
        if(row.offer?.ready){
            const button=operationButton('一键更新',async()=>{
                if(submittingOffer||offerView!==state.view||container.dataset.offer!==key)return;
                submittingOffer=true;
                try{
                    await call('admin/v2/fleet/'+id+'/plugin-update',{actor:model.actor,current:row.plugin_version,
                        digest:model.plugin.digest,revision:row.revision,credential:row.credential_revision});
                    set('status',row.name+' 已提交更新，请等待守护程序回报。');
                }finally{submittingOffer=false;await checkOwnerUpdates()}
            },'更新「'+row.name+'」插件 '+row.plugin_version+' → '+model.plugin.latest+'？\n'+
                (row.process_status==='running'?'更新将请求停服并重启，在线玩家可能断开。':'游戏会保持停止，下次启动时验证版本。'));
            button.className='primary';
            container.append(textNode('small','新版本 '+model.plugin.latest),button);
        }else if(row.plugin_target&&!row.plugin_verified){
            const status={queued:'等待节点验签',waiting_stop:'等待游戏停止',installed:'安装完成，等待新版回报',
                invalid_signature:'验签失败',error:'更新失败',auto_rolled_back:'启动失败，已回滚',no_backup:'缺少备份'};
            container.append(textNode('small',status[row.plugin_job]||row.offer?.hint||'等待更新回报'));
        }else if(row.offer)container.append(textNode('small','新版本 '+model.plugin.latest+' · '+row.offer.hint));
        else if(row.plugin_verified)container.append(textNode('small','已验证 '+row.plugin_target));
    }
    for(const server of state.view?.servers||[])fill(el('offer-'+server.id),server.id);
    fill(el('ownerUpdateDetail'),selectedInstance);
}
async function checkOwnerUpdates(){
    const view=state.view;
    if(!view?.workspace?.owns||view.role!=='owner'||state.active!=='servers'||checkingOffers||submittingOffer)return;
    checkingOffers=true;
    try{
        const result=await call('admin/v2/fleet');
        if(view===state.view){offerView=view;offerModel=result;renderOwnerOffers()}
    }catch{offerModel=null;renderOwnerOffers()}
    finally{checkingOffers=false}
}
setInterval(()=>{if(!document.hidden)checkOwnerUpdates()},10000);
const startupHelp='插件已连接，游戏未就绪。若长时间没有进入等待开局，请检查游戏日志中的插件 ID 警告、域名解析和主服务器连接。更新时先移走旧版和重复的 DLL。';
function roundLabel(round){
    return ({waiting:'已就绪，等待开局',started:'回合进行中',unavailable:'游戏未就绪'})[round]||'未上报回合状态';
}
function connectionState(row){
    if(!row.online)return row.last_poll?'offline':'awaiting';
    if(plannedStop(row))return 'stopped';
    return row.plugin_online?'ready':'plugin';
}
function rememberInstance(id){
    const url=new URL(location.href);
    if(id)url.searchParams.set('server',id);else url.searchParams.delete('server');
    history.replaceState(null,'',url);
}
el('closeInstance').onclick=()=>{
    selectedInstance=null;rememberInstance(null);renderInstanceStatus();el('serverSearch').focus();
};
el('connectionFilter').onchange=renderServerDirectory;
el('resetDirectory').onclick=()=>{
    el('connectionFilter').value='';el('serverSearch').value='';renderServerDirectory();
};
function renderServerDirectory(){
    const needle=value('serverSearch').toLowerCase();
    const filter=value('connectionFilter');
    const rows=state.view.servers.filter(server=>(!filter||filter===connectionState(server))&&
        [server.name,server.host_name,server.id].some(s=>String(s||'').toLowerCase().includes(needle)));
    set('serverCount',rows.length+' / '+state.view.servers.length);
    if(selectedInstance&&!rows.some(row=>row.id===selectedInstance)){
        selectedInstance=null;
        if(state.active==='servers')rememberInstance(null);
    }
    serverTable('serverRows',rows,async serverId=>{
        if(issuedNode&&issuedNode.id!==serverId){
            if(issuedNode.token&&!await StationFeedback.decide('清除并切换','切换前请保存本服部署包。确定清除当前暂存凭据？'))return;
            clearNode();
        }
        selectedInstance=serverId;rememberInstance(serverId);renderInstanceStatus(true);
    });
    if((needle||filter)&&!rows.length)set('serverRows','没有符合条件的逻辑服。');
    renderInstanceStatus();
    renderOwnerOffers();
}
const deploymentNames={managed:'独立服务器守护',platform:'云面板与独立节点',mcsm:'仅插件直连'};
function renderInstanceStatus(scroll=false){
    if(!el('nativeMigration').hidden&&el('nativeMigration').dataset.server!==selectedInstance)closeNativeMigration();
    const server=state.view.servers.find(row=>row.id===selectedInstance);
    el('instanceStatus').hidden=!server;
    if(!server)return;
    const planned=plannedStop(server);
    el('instanceFleet').hidden=!state.view.workspace?.owns;
    el('instanceFleet').href='/v2/fleet.html?server='+encodeURIComponent(server.id);
    set('instanceStatusTitle',server.name+' · 连接详情');
    describeList('instanceStatusDetails',[
        ['ServerId',server.id],['节点连接',server.online?'在线':server.last_poll?'已失联':'等待节点启动'],
        ['最近节点心跳',timeLabel(server.last_poll)],['游戏插件',server.plugin_online?'在线':planned?'随游戏计划停止':server.plugin_seen?'心跳超时':'等待插件加载'],
        ['最近插件回报',timeLabel(server.plugin_seen)],['插件版本',server.plugin_version],
        ...(server.game_kind==='classified'?[['游戏状态',server.online&&server.plugin_online?roundLabel(server.round_state):'等待最新心跳']]:[]),
        ['最近上报的启停归属',server.process_owner==='managed'?'节点守护':server.process_owner==='platform'?'外部面板':'尚未上报'],
        ...(server.game_kind==='classified'?[['下次部署',deploymentNames[server.deploy_mode]||'未设置']]:[])
    ]);
    const owner=state.view.workspace?.owns;
    set('instanceHelp',!server.last_poll?(owner?'首次接入请下载本服完整部署包。已有配置时，直接启动该服的守护程序。':'请联系服主检查节点是否已经启动。'):
        !server.online?'检查对应实例的节点进程，以及它能否连接中心。':planned?'节点仍在线，守护已确认游戏按计划停止。':!server.plugin_online?
            '节点已经连通。请检查插件安装位置、游戏进程和插件日志，再重启游戏实例。':server.round_state==='unavailable'?startupHelp:'节点和游戏插件均已上报，可以检查游戏功能。');
    el('openInstanceTools').hidden=!owner;
    el('openInstancePackage').hidden=!owner;
    el('rotateCredential').hidden=!owner||!!server.center_locked||!!server.update_only;
    if(el('credentialFeedback').dataset.server!==server.id)set('credentialFeedback','');
    el('openNative').hidden=!owner||server.game_kind!=='classified';
    el('nodeUpdatePanel').hidden=!owner||server.game_kind!=='classified';
    renderOwnerOffers();
    set('nodeUpdateState',server.migration_ready?'老服迁移已收到扫描回报':'老服迁移 · 尚未收到近期扫描回报');
    const available=state.view.classifiedDownload;
    const guidance=available&&server.plugin_version===available&&server.plugin_seen
        ?'最近回报的插件版本与安装包一致。请核对守护程序版本。'
        :server.process_owner==='platform'?'面板托管请停服后替换 Plugins 下的插件，保留原配置和凭据。':'使用一键更新或下载后手动替换插件，保留配置和凭据。';
    set('nodeUpdateNote',(available?'安装包插件 v'+available+'。':'')+
        (server.last_poll?guidance:'首次接入请下载完整部署包。已绑定的服可选仅下载更新文件。'));
    el('openInstancePlayers').hidden=!has('live.read')||server.game_kind!=='classified';
    el('instanceRename').hidden=!owner;
    el('instanceName').value=server.name;
    if(scroll)el('instanceStatus').scrollIntoView({block:'nearest'});
}
el('serverSearch').addEventListener('input',()=>renderServerDirectory());
action('refreshInstance',async()=>{await reload();set('status','连接状态已刷新');});
let credentialTarget=null;
action('rotateCredential',async()=>{
    const id=selectedInstance,view=state.view;
    if(!id||!view.workspace?.owns)return;
    const current=await call('admin/nodes/'+id+'/credential');
    if(state.active!=='servers'||id!==selectedInstance||!state.view.workspace?.owns)return;
    credentialTarget=current;
    const server=view.servers.find(s=>s.id===id);
    const mode=current.game_kind==='classified'?(current.deploy_mode||(server?.process_owner==='platform'?'platform':'managed')):'labapi';
    const instructions={
        managed:'先停止本服守护程序，替换密钥后重新启动守护程序，由它启停游戏。',
        platform:'先停止独立节点，替换密钥后重启节点。游戏仍由云面板启停。',
        mcsm:'请在面板停服，替换直连配置后再启动游戏。无需安装守护程序。',
        labapi:'替换节点密钥并更新节点环境变量，再重启 LabAPI 节点。'
    };
    set('credentialTarget',current.name+' · '+(deploymentNames[mode]||'LabAPI 节点'));
    set('credentialSteps','确认后旧凭据立即失效。'+instructions[mode]);
    set('credentialPath',mode==='mcsm'?'Station/direct.txt':mode==='labapi'?'secrets/server.token':'Station/secrets/server.token');
    set('credentialError','');
    el('credentialDialog').showModal();el('credentialCancel').focus();
});
el('credentialCancel').onclick=()=>el('credentialDialog').close();
el('credentialDialog').oncancel=e=>{if(el('credentialConfirm').disabled)e.preventDefault();};
el('credentialDialog').onclose=()=>{credentialTarget=null;};
action('credentialConfirm',async()=>{
    const c=credentialTarget;
    if(!c||c.id!==selectedInstance||!el('credentialDialog').open||state.active!=='servers')return;
    el('credentialCancel').disabled=true;
    set('credentialError','正在准备凭据…');
    try{
        await downloadNodePackage({serverId:c.id,reissue:true,credentialsOnly:true,revision:c.revision,deployRevision:c.deploy_revision});
        if(issuedNode?.id===c.id)clearNode();
        el('credentialDialog').close();
        el('credentialFeedback').dataset.server=c.id;
        set('credentialFeedback',c.name+' 的旧凭据已失效。请从下载的压缩包替换 '+el('credentialPath').textContent+'，重启后检查连接。');
    }catch(error){set('credentialError',error.name==='TypeError'||error.name==='TimeoutError'?'下载中断，凭据可能已变更，请检查下载记录和节点连接后再操作。':error.message);}
    finally{el('credentialCancel').disabled=false;}
});
action('openInstancePackage',()=>openNodePackage(selectedInstance));
action('nodeUpdateDownload',async()=>{
    const id=selectedInstance;
    await downloadNodePackage({serverId:id,filesOnly:true});
    if(id===selectedInstance)set('nodeUpdateNote','已开始下载。按包内说明更新并启动守护程序，约 30 秒后点「检查连接」核对扫描回报。');
});
action('headSetup',()=>openNodePackage(value('headServer')));
action('openInstanceTools',async()=>{
    el('operationServer').value=selectedInstance;
    activeOperation='node';
    openScreen('operations');
});
action('openInstancePlayers',()=>{el('onlineServer').value=selectedInstance;openScreen('online');});
action('instanceRename',async()=>{
    const server=state.view.servers.find(row=>row.id===selectedInstance);
    if(!server)return;
    await call('admin/server/'+server.id+'/name',{name:value('instanceName'),previousName:server.name});
    await reload();
    set('status','逻辑服名称已保存');
},true);

const timeLabel=value=>value?new Date(value).toLocaleString('zh-CN',{hour12:false}):'—';
const nodeLabels={online:'正常',offline:'节点失联',awaiting:'等待接入',plugin:'插件心跳异常',starting:'游戏未就绪',stopped:'计划停服'};
let pendingServer,issuedNode;
action('enroll',async()=>{
    if(issuedNode?.token)throw Error('请先下载上次签发的部署包，再关闭下载面板。');
    const enrollment={name:value('serverName'),game:value('serverGame')};
    const key=JSON.stringify(enrollment);
    if(pendingServer?.key!==key)pendingServer={key,id:crypto.randomUUID()};
    const result=await call('admin/server',{...enrollment,serverId:pendingServer.id});
    pendingServer=null;
    el('enroll').reset();
    showNodePackage(result.serverId,result.nodeToken,enrollment.game,enrollment.name);
    await reload();
},true);
async function openNodePackage(id){
    const server=state.view.servers.find(row=>row.id===id);
    if(!server||!state.view.workspace?.owns)return;
    if(issuedNode?.id===id){
        el('deployment').scrollIntoView({block:'start'});
        return;
    }
    if(issuedNode?.token&&!await StationFeedback.decide('清除并切换','切换游戏服会清除当前页面暂存的节点凭据，确定已保存部署包？'))return;
    showNodePackage(id,null,server.game_kind,server.name);
}
function showNodePackage(id,token,game,name){
    if(!canOpen('servers'))return;
    openScreen('servers');
    const original=state.view.servers.find(row=>row.id===id);
    issuedNode={id,token,game,revision:original?.deploy_revision??0};
    rememberInstance(id);
    el('connectionFilter').value=el('serverSearch').value='';
    set('packageTitle',(name||original?.name||id)+' · 部署方式与下载');
    const version=state.view.classifiedDownload;
    set('packageHint',game==='classified'?(version?'本包插件 v'+version+'。':'')+'完整包解压到游戏根目录，保留 Plugins 和 Station 两个子目录。':'把 Station.Game.LabApi.dll 放进 LabAPI 插件目录。完整包内含证书配置说明。');
    set('downloadNode',token?'下载本服完整部署包':'签发新凭据并下载完整包');
    set('clearNode',token?'清除暂存凭据并关闭':'关闭');
    set('packageNotice','');
    selectedInstance=id;
    el('deploymentForm').reset();
    el('packageMode').value=original?.deploy_mode||(original?.process_owner==='platform'?'platform':'managed');
    el('packagePort').value=original?.deploy_port??original?.package_port??'';
    el('getInstaller').hidden=el('saveDeployment').hidden=game!=='classified';
    el('serverId').value=id;
    el('classifiedDeployment').hidden=game!=='classified';
    el('packagePort').required=game==='classified';
    renderPackageMode();
    renderInstanceStatus();
    el('deployment').hidden=false;
    el('deployment').scrollIntoView({block:'start'});
}
function clearNode(){
    issuedNode=null;
    el('deploymentForm').reset();
    el('serverId').value='';
    el('deployment').hidden=true;
}
action('clearNode',()=>{clearNode();set('status','签发凭据已从当前页面清除');});
function renderPackageMode(){
    set('packageModeHelp',issuedNode?.game!=='classified'?'包内含 LabAPI 插件与节点程序。部署说明列出双向证书和运行参数。':
        (value('packageMode')==='mcsm'?'只安装插件与直连配置，不含守护程序和启动脚本。继续由原面板启动游戏。':
        value('packageMode')==='managed'?'包含插件、守护程序和「启动节点.cmd」。启动节点后可从网页启停游戏和更新插件。':
            '包含插件、独立节点和「启动节点.cmd」。游戏仍由云面板启停。')+
        ' 仅保存不会中断当前连接。切换需停服并重新部署。安装器 30 分钟内有效，放到游戏根目录，以管理员身份运行。签发新包时旧凭据立即失效。');
}
el('packageMode').addEventListener('change',renderPackageMode);
async function configureDeployment(installer){
    const node=issuedNode;
    if(!node||node.busy||!el('deploymentForm').reportValidity())return;
    node.busy=true;
    const mode=value('packageMode'),gamePort=el('packagePort').valueAsNumber;
    try{
        const path='admin/server/'+node.id;
        const res=await call(path+'/deployment',{mode,gamePort,deployRevision:node.revision});
        if(node!==issuedNode)return;
        node.revision=res.revision;
        const server=state.view.servers.find(s=>s.id===node.id);
        if(server)Object.assign(server,{deploy_mode:mode,deploy_port:gamePort,deploy_revision:res.revision});
        renderInstanceStatus();
        set('packageNotice','已保存「'+deploymentNames[mode]+'」和端口 '+gamePort+'，原连接保持不变。');
        if(!installer)return;
        const response=await fetch('/workspace/'+path+'/installer',{method:'POST',headers:{'Content-Type':'application/json','X-Station-Workspace':'1'},body:JSON.stringify({deployRevision:res.revision}),signal:AbortSignal.timeout(30000)});
        if(!response.ok)throw Error((await response.json().catch(()=>null))?.error||'安装器下载失败，请刷新后重试。');
        const file=await response.blob();
        if(node!==issuedNode)return;
        downloadBlob(file,'站点安装器-'+deploymentNames[mode]+'-'+node.id.slice(0,8)+'.exe');
        set('packageNotice','请在 30 分钟内放到游戏根目录，以管理员身份运行后自动部署。成功后安装器移入回收站。请勿转发。');
    }catch(e){if(node===issuedNode)set('packageNotice',e.name==='TypeError'||e.name==='AbortError'||e.name==='TimeoutError'?'无法连接中心，请检查网络后重试。':e.message);}
    finally{node.busy=false;}
}
action('saveDeployment',()=>configureDeployment(false));
action('getInstaller',()=>configureDeployment(true));
function downloadBlob(blob,name){
    const url=URL.createObjectURL(blob);
    const link=document.createElement('a');
    link.href=url;link.download=name;
    document.body.append(link);link.click();link.remove();
    setTimeout(()=>URL.revokeObjectURL(url),6000);
}
async function downloadNodePackage(payload){
    const response=await fetch('/workspace/admin/package',{
        method:'POST',headers:{'X-Station-Workspace':'1','Content-Type':'application/json'},
        body:JSON.stringify(payload),
        signal:AbortSignal.timeout(90000)
    });
    if(!response.ok){
        const error=await response.json().catch(()=>null);
        throw Error(error?.error||'无法下载节点部署包');
    }
    const release=response.headers.get('Content-Disposition')?.match(/Station-1147-D\.[0-9.]+-Classified-Update\.zip/)?.[0];
    downloadBlob(await response.blob(),release||(payload.credentialsOnly?'接入凭据-':payload.filesOnly?'仅更新-':(deploymentNames[payload.instance?.mode]||'完整部署')+'-')+payload.serverId+'.zip');
}
async function requestPackage(filesOnly){
    const node=issuedNode;
    if(!node||node.busy)return;
    node.busy=true;
    set('packageNotice','');
    try{
        const payload={serverId:node.id,filesOnly};
        if(!filesOnly){
            payload.deployRevision=node.revision;
            if(node.game==='classified')payload.instance={
                gameRoot:value('packageRoot'),gamePort:el('packagePort').valueAsNumber,mode:value('packageMode')
            };
            if(node.token)payload.nodeToken=node.token;
            else{
                const credential=await call('admin/nodes/'+node.id+'/credential');
                if(node!==issuedNode||!await StationFeedback.decide('签发并下载','为「'+credential.name+'」签发新凭据并下载完整包？'+
                    (credential.issued?'旧凭据将立即失效，原节点需要重新绑定。仅更新文件请取消。':'请妥善保管包内的本服凭据。')))return;
                payload.reissue=true;
                payload.revision=credential.revision;
            }
        }
        set('packageNotice','正在准备下载…');
        await downloadNodePackage(payload);
        if(node===issuedNode&&payload.instance){
            const s=state.view.servers.find(x=>x.id===node.id);
            if(s&&(s.deploy_mode!==payload.instance.mode||s.deploy_port!==payload.instance.gamePort)){
                node.revision++;
                Object.assign(s,{deploy_mode:payload.instance.mode,deploy_port:payload.instance.gamePort,deploy_revision:node.revision});
                renderInstanceStatus();
            }
        }
        if(node===issuedNode)set('packageNotice',filesOnly?'更新包下载已开始，现有凭据保持不变。':'完整包下载已开始。请妥善保存，安装后在「连接详情」检查回报。');
    }catch(error){
        if(node===issuedNode)set('packageNotice',error.message);
    }finally{node.busy=false;}
}
action('downloadFiles',()=>requestPackage(true));
action('deploymentForm',()=>requestPackage(false),true);
