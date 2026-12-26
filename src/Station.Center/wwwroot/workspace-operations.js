// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';

const serverApi=(server,resource,data)=>api('/api/servers/'+encodeURIComponent(server)+'/'+resource,data);
async function loadBanScope(id,server,enabled){
    const host=el(id),run=Symbol();
    host.run=run;host.hidden=true;host.replaceChildren();host.scope=null;host.branchStamp=null;
    if(!enabled||!has('ban.sync','ban.issue'))return;
    try{
        const {scope,branches,branchStamp}=await serverApi(server,'ban-scope');
        if(host.run===run&&branches?.length){
            host.branchStamp=branchStamp;set(id,'将自动同步封禁至 '+branches.join('、'));host.hidden=false;return;
        }
        if(host.run!==run||!scope?.issue)return;
        host.scope=scope;
        checks(id,[['sync','合作组封禁 · '+scope.names.join('、')]],[]);
        host.hidden=false;
    }catch{
        if(host.run===run){set(id,'未能读取封禁范围，请刷新核对分服设置。');host.hidden=false;}
    }
}
function selectedBanScope(id,server){
    const host=el(id);
    if(host.branchStamp)return {branchStamp:host.branchStamp};
    if(host.hidden||!checked(id).length)return {};
    if(!host.scope?.servers.includes(server))throw Error('服务器已切换，请重新选择封禁范围');
    return {cooperation:host.scope};
}
function operationButton(text,handler,question,kind='danger'){
    const button=textNode('button',text);
    button.type='button';
    button.onclick=async()=>{
        if(button.disabled||question&&!await StationFeedback.decide(text,question,kind,button))return;
        if(question&&!button.isConnected)return;
        button.disabled=true;
        set('status','');
        try{await handler();}
        catch(error){set('status',error.message);}
        finally{button.disabled=false;}
    };
    return button;
}
function operationSearchField(name,label,type='text',attributes={}){
    const wrapper=textNode('label',label);
    const input=document.createElement(type==='textarea'||type==='select'?type:'input');
    if(input.tagName==='INPUT')input.type=type;
    input.name=name;
    Object.assign(input,attributes);
    wrapper.append(input);
    return [wrapper,input];
}
function listChoices(select,options){
    select.replaceChildren(...options.map(([key,label])=>new Option(label,key)));
}
function operationEditor(container,title,fields,onSubmit,label='保存'){
    const form=document.createElement('form');
    form.className='operation-editor';
    const controls=Object.fromEntries(fields.map(spec=>{
        const [wrapper,input]=operationSearchField(...spec);
        form.append(wrapper);
        return [input.name,input];
    }));
    const button=textNode('button',label,'primary');
    form.append(button);
    form.onsubmit=async event=>{
        event.preventDefault();
        if(button.disabled)return;
        button.disabled=true;
        try{await onSubmit(controls);}
        catch(error){const notice=form.closest('dialog')?.querySelector('[role=alert]');if(notice)notice.textContent=error.message;else set('status',error.message);}
        finally{button.disabled=false;}
    };
    container.append(textNode('h3',title),form);
    return controls;
}
let activeOperation='rules';
let operationRequest=0;
const dispositionLabels={popup:'警告弹窗',broadcast:'点名广播',mute:'静音',kick:'移出服务器',ban:'本地限时封禁'};
const operationalStatus={
    queued:'已排队',paused:'已暂停',waiting_stop:'等待停服',invalid_signature:'签名验证失败',installed:'已替换文件',rolled_back:'已回滚',
    auto_rolled_back:'启动失败，已回滚',no_backup:'缺少上一版备份',not_installed:'版本未安装',error:'执行失败',
    cancelled:'已取消',registered:'已登记本地封禁',player_unavailable:'玩家不在线',unsupported:'此适配器不支持',
    invoked:'原生操作已调用',expired:'过期',unknown:'执行结果未知',Pending:'待审核',Approved:'通过',Rejected:'驳回'
};
function showOperationTable(container,headers,rows,empty){
    const key='operationRows';
    const previous=el(key);
    if(previous)previous.remove();
    const element=document.createElement('div');
    element.id=key;
    container.append(element);
    tableAt(key,headers,rows,empty);
}
async function openOperations(){
    const owner=state.view.workspace?.owns;
    const tabs=[
        ...(has('rule.read','rule.edit')?[['rules','警告规则']]:[]),
        ...(has('template.edit')?[['templates','处罚模板']]:[]),
        ...(has('proposal.read','proposal.submit')?[['proposals','全局提案']]:[]),
        ...(has('audit.read')?[['events','游戏事件']]:[]),
        ...(owner?[['sync','合作同步'],['node','节点与发布'],['notice','游戏公告']]:[])
    ];
    if(!tabs.some(([key])=>key===activeOperation))activeOperation=tabs[0]?.[0];
    el('operationTabs').replaceChildren(...tabs.map(([key,title])=>{
        const button=operationButton(title,async()=>{activeOperation=key;await openOperations();});
        button.toggleAttribute('aria-current',key===activeOperation);
        return button;
    }));
    const server=value('operationServer'),run=++operationRequest;
    const host=el('operationContent');
    host.replaceChildren(textNode('p','正在加载…'));
    if(!server||!activeOperation)return;
    const context={server,owner,host};
    const render=await operationPanels[activeOperation](context);
    if(run!==operationRequest||state.active!=='operations')return;
    host.replaceChildren();
    render();
}
el('operationServer').addEventListener('change',()=>openOperations().catch(error=>set('status',error.message)));

function operationSaved(message){
    return openOperations().then(()=>set('status',message));
}
const operationPanels={
    async rules({server,owner,host}){
        const [rules,config,dispositions]=await Promise.all(['rules','moderation-config','dispositions'].map(resource=>serverApi(server,resource)));
        return ()=>{
            if(owner){
                const [box,input]=operationSearchField('enabled','执行自动处置','checkbox',{checked:config[0].auto_actions});
                box.className='inline-check';
                host.append(box,operationButton('保存处置开关',async()=>{
                    await serverApi(server,'automation',{enabled:input.checked});await operationSaved('自动处置设置已保存');
                }));
                const reset=operationEditor(host,'清空玩家有效警告计数',[['player','玩家 UID','text',{required:true,maxLength:128}]],async fields=>{
                    if(!await StationFeedback.decide('清空警告计数','清空这名玩家的本服警告计数？已执行的处罚仍可在记录中查看。'))return;
                    await serverApi(server,'reset',{player:fields.player.value.trim()});await operationSaved('有效计数已清空');
                },'清空计数');
                labelPlayerInput(reset.player,serverGame(server));
            }
            let current=null,editor=null;
            const selectRule=rule=>{
                current=rule;
                editor.threshold.value=rule?.threshold??'';
                editor.disposition.value=rule?.action||'popup';
                editor.seconds.value=rule?.seconds||'';
                editor.seconds.disabled=!['ban','mute'].includes(editor.disposition.value);
            };
            if(has('rule.edit')){
                editor=operationEditor(host,'编辑阈值规则',[
                    ['threshold','有效警告次数','number',{min:1,max:10000,required:true}],
                    ['disposition','处置动作','select'],['seconds','持续秒数','number',{min:1,max:31536000}]
                ],async fields=>{
                    await serverApi(server,'rules',{action:current?'edit':'create',ruleId:current?.family,version:current?.version,
                        threshold:fields.threshold.valueAsNumber,disposition:fields.disposition.value,seconds:fields.seconds.valueAsNumber||0});
                    await operationSaved('警告规则已保存');
                });
                const game=state.view.servers.find(item=>item.id===server)?.game_kind;
                listChoices(editor.disposition,Object.entries(dispositionLabels).filter(([key])=>key==='ban'||game==='classified'&&key!=='mute'||rules.some(rule=>rule.action===key)));
                editor.disposition.onchange=()=>{editor.seconds.disabled=!['ban','mute'].includes(editor.disposition.value);};
                selectRule(null);
                if(!editor.disposition.value)editor.disposition.selectedIndex=0;
                editor.disposition.onchange();
                host.append(operationButton('新增规则',()=>selectRule(null)));
            }
            showOperationTable(host,['阈值','处置','版本','管理'],rules.map(rule=>[
                rule.threshold+' 次',dispositionLabels[rule.action]||rule.action,rule.version,
                editor?[operationButton('编辑',()=>selectRule(rule)),operationButton('删除',async()=>{
                    await serverApi(server,'rules',{action:'delete',ruleId:rule.family,version:rule.version});await operationSaved('规则已删除');
                },'删除这条警告规则？')]:[]
            ]),'暂无警告规则。');
            host.append(textNode('h3','最近自动处置回执'),...dispositions.slice(0,20).map(row=>
                textNode('div',timeLabel(row.created_at)+' · '+playerLabel(row.player,row.nickname)+' · '+(dispositionLabels[row.action]||row.action)+' · '+(operationalStatus[row.current_state]||row.current_state),'record')));
        };
    },
    async templates({server,owner,host}){
        const [templates,config]=await Promise.all(['templates','moderation-config'].map(resource=>serverApi(server,resource)));
        const times=owner?(await serverApi(server,'durations'))[0].duration_presets:[];
        return ()=>{
            if(owner){
                operationEditor(host,'本服常用时长',[
                    ['presets','用逗号分隔，按填写顺序显示在处罚框下方。留空清除。','text',{value:times.join(', '),placeholder:'例如 30s, 15m, 2h, 1d30h'}]
                ],async fields=>{
                    const presets=fields.presets.value.split(/[,，\n]/).map(StationDuration.normalize).filter(Boolean);
                    presets.forEach(StationDuration.parse);
                    await serverApi(server,'durations',{presets});await operationSaved('常用时长已保存');
                },'保存常用时长');
                const [box,input]=operationSearchField('translate','处罚理由自动追加英文翻译','checkbox',{checked:config[0].translate});
                box.className='inline-check';
                host.append(box,operationButton('保存翻译开关',async()=>{
                    await serverApi(server,'translation',{enabled:input.checked});await operationSaved('翻译设置已保存');
                }));
                if(config[0].translate)host.append(operationButton('补译失败记录',()=>{
                    document.dispatchEvent(new CustomEvent('station:translate',{detail:server}));
                }));
            }
            let current=null;
            const editor=operationEditor(host,'编辑预设处罚理由',[
                ['tag','标签','text',{maxLength:64}],['kind','用途','select'],
                ['body','理由正文','textarea',{maxLength:1000,required:true}],
                ['low','建议最短时长（可选）','text',{placeholder:'例如 30m'}],
                ['high','建议最长时长（可选）','text',{placeholder:'例如 2h，允许超出建议范围'}]
            ],async fields=>{
                const low=fields.low.value.trim(),high=fields.high.value.trim();
                const minSeconds=low||high?StationDuration.parse(low||high):null;
                const maxSeconds=low||high?StationDuration.parse(high||low):null;
                if((low||high)&&(!minSeconds||!maxSeconds||minSeconds>maxSeconds))throw Error('请填写有效的建议时长范围');
                await serverApi(server,'templates',{action:current?'edit':'create',templateId:current?.id,version:current?.version,
                    minSeconds,maxSeconds,kind:fields.kind.value,tag:fields.tag.value.trim(),body:fields.body.value.trim()});
                await operationSaved('预设理由已保存');
            });
            listChoices(editor.kind,[['both','警告与封禁'],['warning','警告'],['ban','封禁']]);
            const edit=template=>{
                const bounds=StationDuration.bounds(template);
                editor.low.value=bounds?StationDuration.format(bounds[0]):'';
                editor.high.value=bounds?StationDuration.format(bounds[1]):'';
                current=template;editor.tag.value=template?.tag||'';editor.body.value=template?.body||'';editor.kind.value=template?.kind||'both';
            };
            host.append(operationButton('新增模板',()=>edit(null)));
            showOperationTable(host,['标签','理由','用途','建议时长','管理'],templates.map(item=>[
                item.tag||'—',item.body,{both:'警告与封禁',warning:'警告',ban:'封禁'}[item.kind],
                StationDuration.bounds(item)?.map(StationDuration.format).join(' – ')||'未设置',
                [operationButton('编辑',()=>edit(item)),operationButton('删除',async()=>{
                    await serverApi(server,'templates',{action:'delete',templateId:item.id,version:item.version});await operationSaved('模板已删除');
                },'删除该预设理由？')]
            ]),'暂无预设理由。');
        };
    },
    async sync({server,host}){
        const [data,invites,peers,preview]=await Promise.all([...['moderation-config','invites','sync-state'].map(resource=>serverApi(server,resource)),
            serverApi(server,'ban-scope').catch(()=>null)]);
        return ()=>{
            const config=data[0];
            const change=async(action,extra={})=>{
                await serverApi(server,'cooperation',{action,...extra});await operationSaved('合作关系已更新');
            };
            const automatic=!!preview?.branches?.length;
            const current=state.view.servers.find(s=>s.id===server)?.name||'当前服';
            host.append(textNode('h2','分服同步'));
            if(automatic){
                host.append(textNode('strong','封禁与解封 · 双向自动同步'),
                    textNode('p',current+' ↔ '+preview.branches.join('、'),'record'),
                    textNode('p','任一服新增手动封禁都会同步。解封时只解除当前组内的同批封禁，历史封禁不会补发。'));
            }else if(!preview){
                host.append(textNode('p','暂时无法读取封禁同步范围，请刷新后重试。'));
            }else{
                host.append(textNode('p','当前服未启用分服自动封禁。'));
            }
            host.append(operationButton('管理分服同步组',()=>openScreen('branches')));
            host.append(textNode('h2','合作同步'),textNode('p',config.sync_group?
                (config.sync_enabled?'同步中':'同步已暂停')+' · '+config.sync_group:'当前未加入合作组'));
            if(config.sync_group){
                host.append(operationButton(config.sync_enabled?'暂停合作同步':'恢复合作同步',()=>change(config.sync_enabled?'disable':'enable')),
                    operationButton('退出合作组',()=>change('leave'),'退出将收回按合作组授予的权限，已有封禁和单独授权保留。确认退出？'));
                if(automatic){
                    host.append(textNode('p','封禁范围由分服同步组决定。暂停或退出合作组不会关闭分服同步。'));
                }else if(preview&&config.sync_enabled){
                    if(preview.scope?.issue){
                        host.append(textNode('p','可选合作组封禁 · '+preview.scope.names.join('、')),
                            textNode('p','默认仅封本服，勾选「合作组封禁」后才会联动。'));
                    }else{
                        host.append(textNode('p','当前没有可联动封禁的合作服。请核对同一服主下的游戏类型和合作同步状态。'));
                    }
                }
                host.append(operationButton('按合作组授权',async()=>{await reload();showTeamTab('roles');openScreen('team');}));
            }
            if(config.sync_enabled)host.append(operationButton('校对规则与模板',()=>change('reconcile'),
                '按合作组中最近的版本校对规则和模板？历史警告不重新计数。'));
            if(peers.length){
                host.append(textNode('h3','组内逻辑服'),...peers.map(peer=>textNode('div',peer.name+' · '+
                    (peer.sync_enabled?'同步中':'暂停')+' · '+peer.rules+' 条规则 · '+peer.templates+' 个模板','record')));
            }
            operationEditor(host,'邀请合作服',[['destination','目标逻辑服 ServerId','text',{required:true,maxLength:36}]],
                fields=>change('invite',{destination:fields.destination.value.trim()}),'发起邀请');
            showOperationTable(host,['建立时间','对方 ServerId','状态','操作'],invites.map(invite=>[
                timeLabel(invite.created_at),invite.source===server?invite.destination:invite.source,
                {pending:'待处理',accept:'已接受',reject:'已拒绝',cancelled:'已取消',expired:'已过期'}[invite.status]||invite.status,
                invite.destination===server&&invite.status==='pending'?
                    [operationButton('接受',()=>change('accept',{invite:invite.id})),operationButton('拒绝',()=>change('reject',{invite:invite.id}))]:[]
            ]),'没有合作邀请。');
        };
    },
    async node({server,host}){
        const [credential,process,rollout,hosts]=await Promise.all([
            call('admin/nodes/'+server+'/credential'),serverApi(server,'process'),serverApi(server,'rollout'),call('admin/hosts')
        ]);
        return ()=>{
            const status=process[0],release=rollout[0];
            const manifest=release&&JSON.parse(release.manifest);
            host.append(textNode('h2','节点与发布'),textNode('p',
                '上次节点心跳 '+timeLabel(status.last_poll)+' · 策略确认 '+timeLabel(status.acknowledged_at)));
            operationEditor(host,'登记主机',[
                ['name','主机名称','text',{required:true,maxLength:70,placeholder:'例如 华南物理机 A'}]
            ],async fields=>{
                const node=await call('admin/hosts',{name:fields.name.value.trim()});
                await call('admin/nodes/'+server+'/host',{nodeId:node.id});
                await operationSaved('已登记主机，并归入当前逻辑服');
            },'登记并分配');
            const place=operationEditor(host,'调整当前逻辑服的主机归属',[['node','主机','select']],async fields=>{
                await call('admin/nodes/'+server+'/host',{nodeId:fields.node.value||null});
                await operationSaved('主机归属已更新');
            });
            listChoices(place.node,[['','未分配'],...hosts.map(node=>[node.id,node.name+' · '+node.instances+' 个逻辑服'])]);
            place.node.value=status.node_id||'';
            host.append(textNode('p',credential.issued?'已签发节点凭据':'当前没有有效节点凭据'),
                operationButton(credential.issued?'更换接入凭据':'签发接入凭据',async()=>{
                    openScreen('servers');
                    if(state.active!=='servers')return;
                    selectedInstance=server;renderInstanceStatus(true);
                    el('rotateCredential').click();
                }));
            if(credential.issued)host.append(operationButton('撤销凭据',async()=>{
                await call('admin/nodes/'+server+'/credential',{action:'revoke',revision:credential.revision});
                if(state.active==='operations')await openOperations();
                set('status','节点凭据已撤销。');
            },'撤销后该实例无法继续访问中心。继续？'));
            if(status.process_owner==='platform'){
                host.append(textNode('p','由云平台托管进程与插件文件。请在云平台执行启停和更新。'));return;
            }
            if(status.process_owner!=='managed'){
                host.append(textNode('p','等待节点上报守护归属，确认后可安排启停和更新。'));return;
            }
            const processNames={running:'运行',stopped:'停止',starting:'启动中',stopping:'停止中',cooldown:'重启冷却',restart_limit:'达到重启上限',supervisor_error:'守护异常'};
            host.append(textNode('p','实际进程 '+(processNames[status.process_status]||status.process_status||'未回报')+
                ' · 目标 '+(processNames[status.desired_process]||'未设置')),
                ...[['启动','running',false],['停服','stopped',false],['解除挂起并重试','running',true]].map(([title,desired,reset])=>
                    operationButton(title,async()=>{await serverApi(server,'process',{desired,reset});await operationSaved('已提交，等待节点确认');},desired==='stopped'?'游戏进程将停止，在线玩家会断开，未保存的进度可能丢失。':'向本服守护程序发送启动请求。',desired==='stopped'?'danger':'near')));
            host.append(textNode('p',manifest?'发布 '+manifest.Version+' · '+(operationalStatus[release.status]||release.status):'暂无插件发布任务'));
            if(release){
                const control=async action=>{
                    await serverApi(server,'rollout',{action,revision:release.revision});await operationSaved('任务状态已保存');
                };
                if(release.status==='queued'&&!release.delivered_at)host.append(operationButton('暂停',()=>control('pause')));
                if(release.status==='paused')host.append(operationButton('继续',()=>control('resume')));
                if(['queued','paused'].includes(release.status)&&!release.delivered_at)
                    host.append(operationButton('取消更新任务',()=>control('cancel'),'仅取消本次尚未下发的更新，当前插件保持原样。','near'));
                if(['error','invalid_signature','auto_rolled_back','no_backup','not_installed'].includes(release.status))
                    host.append(operationButton('重新排队',()=>control('retry'),'将使用同一个签名插件重试更新。','near'));
            }
            operationEditor(host,'上传签名插件',[
                ['file','插件 DLL','file',{accept:'.dll',required:true}],['version','版本号','text',{required:true,maxLength:64}],
                ['signature','发布签名','textarea',{required:true,maxLength:3000}]
            ],async fields=>{
                const content=await fileContent(fields.file.files[0],1024*1024);
                if(!await StationFeedback.decide('安排安装','已签名的插件将在下次停服时安装。','near'))return;
                await serverApi(server,'release',{content,version:fields.version.value.trim(),signature:fields.signature.value.trim()});
                await operationSaved('已提交发布，等待节点处理');
            },'提交签名插件');
            if(release)host.append(operationButton('安排回滚',async()=>{
                await serverApi(server,'rollback',{});await operationSaved('已安排回滚');
            },'回滚本服插件文件？'));
        };
    },
    async proposals({server,host}){
        const submit=has('proposal.submit');
        const [proposals,bans]=await Promise.all([serverApi(server,'proposals'),submit?serverApi(server,'proposal-candidates'):[]]);
        return ()=>{
            if(submit&&bans.length){
                let requestId=crypto.randomUUID();
                const editor=operationEditor(host,'提交全局封禁提案',[
                    ['ban','本服有效封禁','select',{required:true}],['days','建议天数（留空为永久）','number',{min:1,max:24855}],
                    ['description','申请说明','textarea',{required:true,maxLength:1000}],
                    evidenceField()
                ],async fields=>{
                    await serverApi(server,'proposals',{requestId,localBanId:fields.ban.value,
                        seconds:fields.days.value?fields.days.valueAsNumber*86400:null,
                        description:fields.description.value.trim(),screenshots:readScreenshots(fields.file)});
                    await operationSaved('提案已提交中心审核');
                },'提交审核');
                editor.file.form.oninput=()=>{requestId=crypto.randomUUID();};
                setupEvidenceFiles(editor.file);
                listChoices(editor.ban,bans.map(ban=>[ban.id,playerLabel(ban.player,ban.nickname)+' · '+timeLabel(ban.at)]));
            }else if(submit)host.append(textNode('p','当前没有可提交审核的本地封禁。'));
            showOperationTable(host,['玩家','提案时间','状态','申请说明','审核意见'],proposals.map(row=>[
                playerLabel(row.player,row.nickname),timeLabel(row.created),operationalStatus[row.status]||row.status,row.description,row.review_comment||'—'
            ]),'没有本人提交的提案。');
        };
    },
    async events({server,host}){
        return ()=>{
            let next=null;
            const load=async(fields,before)=>{
                const query=new URLSearchParams({kind:fields.kind.value,player:fields.player.value.trim()});
                if(before)query.set('before',before);
                const data=await serverApi(server,'events?'+query);
                if(!fields.kind.isConnected)return;
                next=data.next;
                more.disabled=!next;
                showOperationTable(host,['时间','事件','玩家','关联玩家'],data.rows.map(row=>[
                    timeLabel(row.at),gameEventNames[row.kind]||row.kind,gameEventDetail(row),'—'
                ]),'该条件下没有游戏事件。');
            };
            const fields=operationEditor(host,'游戏事件检索',[
                ['kind','事件类型','select'],['player','玩家 UID','text',{maxLength:128}]
            ],values=>load(values),'查询');
            labelPlayerInput(fields.player,serverGame(server));
            listChoices(fields.kind,[['','全部'],...Object.entries(gameEventNames)]);
            const more=operationButton('更早的事件',()=>load(fields,next));
            more.disabled=true;
            host.append(more);
            fields.kind.form.requestSubmit();
        };
    },
    async notice({server,host}){
        const rows=await serverApi(server,'announcements');
        return ()=>{
            operationEditor(host,'定时游戏公告',[
                ['title','标题','text',{required:true,maxLength:80}],['body','游戏广播正文','text',{required:true,maxLength:174}],
                ['starts','开始时间','datetime-local',{required:true}],['expires','结束时间','datetime-local',{required:true}]
            ],async fields=>{
                await serverApi(server,'announcements',{action:'publish',title:fields.title.value.trim(),body:fields.body.value.trim(),
                    starts:new Date(fields.starts.value).toISOString(),expires:new Date(fields.expires.value).toISOString(),game:true,player:false});
                await operationSaved('公告已排期');
            },'发布');
            showOperationTable(host,['标题','开始','结束','管理'],rows.map(row=>[row.title,timeLabel(row.starts),timeLabel(row.expires),
                row.revoked?'已撤回':Date.parse(row.expires)<=Date.now()?'已到期':operationButton('撤回',async()=>{
                    await serverApi(server,'announcements',{action:'revoke',announcementId:row.id});await operationSaved('公告已撤回');
                },'撤回这条游戏公告？')
            ]),'暂无本服公告。');
        };
    }
};

