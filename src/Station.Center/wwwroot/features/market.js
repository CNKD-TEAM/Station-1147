// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
window.StationMarket=(()=>{
    const root=el('market'),url='/workspace/admin/',call=(path,body)=>api(url+path,body);
    let epoch=0,release=()=>{},chosen='',target='',poll=0;
    function close(){epoch++;release();release=()=>{};clearInterval(poll);root.replaceChildren();}
    function add(parent,tag,text='',css=''){
        const n=document.createElement(tag);n.textContent=text;n.className=css;parent.append(n);return n;
    }
    const row=(p,c='market-stack')=>add(p,'div','',c);
    const msg=t=>set('status',t);
    function button(p,name,fn,style='secondary'){
        const b=add(p,'button',name,style);b.type='button';
        b.onclick=async()=>{
            if(b.disabled)return;
            b.disabled=true;
            try{await fn();}catch(e){msg(e.message);}finally{b.disabled=false;}
        };return b;
    }
    function select(p,label,options){
        const n=add(add(p,'label',label),'select');
        for(const [id,name] of options)n.add(new Option(name,id));return n;
    }
    const phases={written:'已写入，重启游戏服后加载',removed:'文件已移除，重启后完全卸载',failed:'文件操作失败，请检查占用或下载安装包',downloaded:'已生成安装包，等待游戏连接',disabled:'已停用，待手动移除文件',timeout:'任务超时，未确认文件状态'};
    function phase(s){
        if(s.pending)return s.operation==='uninstall'?'正在卸载':'正在安装';
        if(s.operation)return '任务超时，请核对文件';
        if(s.connected)return '已连接 · '+s.listeners+' 人可接收';
        return phases[s.result]||(s.installed?'已安装 · 当前离线':s.present?'检测到文件，等待连接':'未安装');
    }
    async function open(){
        close();const current=epoch;
        const model=await call('market');if(current!==epoch)return;
        for(const entry of model.pages||[]){
            const card=row(root,'surface market-section');
            add(card,'h3',entry.name+' · '+entry.server);
            const info=add(card,'details');add(info,'summary','打开管理页');
            add(info,'h4',entry.pages.web.title);
            for(const block of entry.pages.web.blocks){add(info,'strong',block.title);add(info,'p',block.text)}
        }
        if(model.pages?.length&&!model.servers.length)return;
        const plugin=model.plugins[0]||(model.offers?.length?{name:'',version:''}:null);
        if(!plugin){add(root,'p','暂无通过服务端、权限和三端界面校验的插件。','surface');return;}
        const owner=model.owner;
        const list=model.servers.sort((a,b)=>Number(b.connected)-Number(a.connected)||Number(b.online!==null)-Number(a.online!==null));
        if(!list.length){add(root,'p',owner?'没有可管理的游戏服。':'你所在的管理组还没有可用的插件。','surface');return;}
        const server=list.find(s=>s.id===chosen)||list[0];chosen=server.id;
        const bar=row(root,'market-bar');
        const picker=select(bar,'游戏服',list.map(s=>[s.id,s.name+' · '+phase(s)]));picker.value=chosen;
        picker.onchange=()=>{chosen=picker.value;target='';open().catch(e=>msg(e.message));};
        button(bar,'刷新',open);
        const offer=model.offers?.find(o=>o.plugin==='voice');
        const paid=offer?.cents>0&&!server.allowed;
        if(owner&&model.offers){
            button(bar,'我的订单',()=>openScreen('developer'));
            if(server.installed&&!server.pending&&!paid)button(bar,'管理已安装的语音',()=>manage());
        }
        const item=row(root,'surface market-section');
        if(owner&&model.offers){
            for(const p of model.offers){
                if(p.plugin==='voice')root.append(item);
                else StationDeveloper.offer(root,p,server,model);
            }
            if(!model.plugins.length||!offer&&!server.installed&&!server.present)item.hidden=true;
        }
        const summary=row(item,'market-item'),mark=row(summary,'market-wave');mark.setAttribute('aria-hidden','true');
        for(let i=0;i<5;i++)add(mark,'i');
        const main=row(summary,'market-main');add(main,'div',plugin.name+'  ·  '+plugin.version,'market-title');
        add(main,'p',phase(server),'market-note');
        if(offer)add(main,'span',(offer.recommended?'推荐 · ':'')+StationDeveloper.describe(offer),'dev-tag');
        const actions=row(summary,'market-actions');
        add(item,'p',plugin.description,'market-description');
        if(server.installed&&!server.pending&&!paid)button(actions,'打开管理页',manage,'primary');
        if(owner){
            if(paid&&offer.published)StationDeveloper.buy(item,offer,server,model);
            if(!paid&&offer?.published!==false&&model.visible!==false){
            if(server.automatic&&!server.connected&&!server.pending&&server.result!=='written')button(actions,server.present?'重新安装':'自动安装',()=>change('install'),'primary');
            button(actions,'下载安装包',()=>change('download'),server.automatic||server.installed?'secondary':'primary').disabled=server.pending;
        }
        }

        if(owner){
            if(!paid&&!server.automatic)add(item,'p','当前没有可写入的安装代理。下载后停服，解压到游戏根目录并重启。整包含本服配置，请勿发给玩家。','market-note');
            if(server.installed||server.present||server.result==='disabled'){
                const tools=add(item,'details');add(tools,'summary','停用与卸载');
                add(tools,'p','只处理本服的 Plugins/Station.Voice.Classified.dll 和 Station/voice.txt。');
                if(server.automatic)button(tools,'卸载插件',()=>change('uninstall'),'market-danger').disabled=server.pending;
                else{
                    add(tools,'p','无写入权限。停用后需停服并手动删除以上文件。');
                    if(server.installed)button(tools,'停用并撤销授权',()=>change('disable'),'market-danger');
                }
            }
        }
        const pane=row(root);
        if(server.pending)poll=setInterval(()=>open().catch(e=>msg(e.message)),3500);
        if(target&&server.installed&&!paid){target='';await manage();}
        async function change(action){
            const question={uninstall:'卸载本服语音插件并撤销所有管理组授权？完成后需要重启游戏服。',disable:'立即停用本服语音并撤销授权？',install:'写入本服语音插件和配置？不会自动重启。',download:'生成仅供本服使用的安装包？新的待激活配置将替换上一次未使用的配置，24 小时内首次启用。'};
            if(!confirm(server.name+' · '+question[action]))return;
            const payload={server:server.id,plugin:plugin.id,action};
            if(action==='download'){
                const res=await fetch(url+'market',{method:'POST',headers:{'Content-Type':'application/json','X-Station-Workspace':'1'},body:JSON.stringify(payload)});
                if(!res.ok||!res.headers.get('Content-Type')?.includes('application/zip'))throw Error((await res.json().catch(()=>({}))).error||'无法下载安装包');
                const a=document.createElement('a');a.download='Station-Voice-'+server.id+'.zip';a.href=URL.createObjectURL(await res.blob());a.click();setTimeout(()=>URL.revokeObjectURL(a.href),60000);
            }else await call('market',payload);
            if(current===epoch)await open();
        }
        async function manage(){
            const payload=await call('market/'+plugin.id+'/'+server.id+'/web');
            if(current!==epoch)return;
            const digest=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(payload.raw))),b=>b.toString(16).padStart(2,'0')).join('').toUpperCase();
            const view=JSON.parse(payload.raw);
            if(view.schema!==1||digest!==model.hashes.web||view.plugin!==plugin.id||view.version!==plugin.version||view.platform!=='web')throw Error('插件界面版本或校验不匹配，请刷新插件市场');
            if(current!==epoch)return;
            release();clearInterval(poll);pane.replaceChildren();item.hidden=true;
            for(const child of [...root.children])if(child!==bar&&child!==pane)child.hidden=true;
            const area=row(pane,'surface market-section'),top=row(area,'market-item');
            add(top,'h2',view.title);button(top,'返回市场',open);
            const tabs=row(area,'market-tabs'),content=row(area);
            const voiceTab=button(tabs,'广播',showVoice);let permsTab;
            if(owner)permsTab=button(tabs,'管理组权限',showPermissions);
            function showVoice(){
                release();clearInterval(poll);content.replaceChildren();
                voiceTab.setAttribute('aria-pressed','true');permsTab?.setAttribute('aria-pressed','false');
                broadcast(content,view,server,list,payload.grants);
            }
            function showPermissions(){
                release();clearInterval(poll);content.replaceChildren();
                voiceTab.setAttribute('aria-pressed','false');permsTab.setAttribute('aria-pressed','true');
                if(!payload.groups.length){add(content,'p','请先在成员管理中给管理组分配当前服。');return;}
                const pick=select(content,'本服管理组',payload.groups.map(g=>[g.id,g.name]));
                const fields=row(content),save=button(content,'保存权限',async()=>{
                    const permissions=Array.from(fields.querySelectorAll('input:checked'),i=>i.value),group=pick.value;
                    await call('market',{action:'grant',server:server.id,plugin:plugin.id,group,permissions});
                    payload.groups.find(g=>g.id===group).permissions=permissions;msg('已保存 '+server.name+' 的管理组权限。');
                },'primary');
                pick.onchange=()=>{
                    fields.replaceChildren();const group=payload.groups.find(g=>g.id===pick.value);
                    for(const perm of plugin.permissions){
                        const label=add(fields,'label','','market-check'),i=add(label,'input');
                        i.type='checkbox';i.value=perm.id;i.checked=group.permissions.includes(i.value);label.append(perm.name);
                        i.onchange=()=>{if(i.value!=='view'&&i.checked)fields.querySelector('input[value=view]').checked=true;
                            if(i.value==='view'&&!i.checked)for(const n of fields.querySelectorAll('input'))n.checked=false;};
                    }
                };pick.onchange();
            }
            showVoice();
        }
    }
    function encode(bytes){
        let text='';for(let i=0;i<bytes.length;i+=16384)text+=String.fromCharCode(...bytes.subarray(i,i+16384));return btoa(text);
    }
    function samples(input,hz){
        const output=new Int16Array(Math.floor(input.length*8000/hz));
        for(let i=0;i<output.length;i++){
            const a=Math.floor(i*hz/8000),end=Math.floor((i+1)*hz/8000);let n=0;
            for(let j=a;j<end;j++)n+=input[j];
            output[i]=Math.round(Math.max(-1,Math.min(1,n/(end-a)))*32767);
        }
        return new Uint8Array(output.buffer);
    }
    function wav(data){
        const header=new ArrayBuffer(44),v=new DataView(header);
        for(const [i,s] of [[0,'RIFF'],[8,'WAVEfmt '],[36,'data']])for(let j=0;j<s.length;j++)v.setUint8(i+j,s.charCodeAt(j));
        for(const [i,x] of [[4,data.length+36],[16,16],[20,1],[22,1],[24,8000],[28,16000],[32,2],[34,16],[40,data.length]])v[i===20||i===22||i===32||i===34?'setUint16':'setUint32'](i,x,true);
        return new Blob([header,data],{type:'audio/wav'});
    }
    function broadcast(panel,view,s,list,grants){
        const labels=Object.fromEntries(view.blocks.filter(b=>grants.includes(b.permission)).map(b=>[b.type,b.title]));
        const split=row(panel,'market-split'),left=row(split),right=row(split);
        const ranges=[['single','当前服 · '+s.name]];
        if(s.branch)ranges.push(['group','分服组 · '+s.branch_name]);
        if(list.length>1)ranges.push(['all','所有已授权且可接收的服']);
        const range=select(left,labels.targets,ranges);
        const status=row(left),note=add(left,'p',view.hint,'market-note');note.setAttribute('role','status');
        let ready=[],pcm=null,mode='',source='',job=null,dispose=false,stopMic=null,busy=false,revision=0;
        const send=(action,args={},ids=[s.id])=>call('voice',{action,server:ids[0],servers:ids,...args});
        const modes=view.blocks.filter(b=>labels[b.type]&&['pushToTalk','recorder','synthesizer','audioFile'].includes(b.type));
        const tabs=row(right,'market-tabs'),studio=row(right),player=add(right,'audio');player.controls=true;player.hidden=true;
        const submit=button(right,labels.submit,async()=>{
            if(!pcm||!ready.length)return;
            const ids=recipients(mode);
            if(!ids.length)throw Error('当前范围没有具备此项权限的可接收服');
            const names=list.filter(x=>ids.includes(x.id)).map(x=>x.name);
            if(!confirm('向 '+names.join('、')+' 发送 '+(pcm.length/16000).toFixed(1)+' 秒语音？未加载接收插件的玩家听不到。'))return;
            await send('start',{mode,data:encode(pcm)},ids);note.textContent='已提交，等待游戏端播放回执。';await update();
        },'primary');submit.hidden=true;
        function clear(){
            ++revision;pcm=null;player.pause();player.hidden=submit.hidden=true;
            if(source)URL.revokeObjectURL(source);source='';player.removeAttribute('src');
        }
        function preview(bytes,kind){
            if(dispose)return;
            if(bytes.length<800||bytes.length>960000)throw Error('请使用 0.05 至 60 秒的音频');
            clear();pcm=bytes;mode=kind;source=URL.createObjectURL(wav(bytes));player.src=source;
            player.hidden=submit.hidden=false;submit.disabled=!ready.length;note.textContent='可先试听，再确认发送。';
        }
        function targets(){return list.filter(x=>x.installed&&(range.value==='all'||(range.value==='group'?x.branch===s.branch:x.id===s.id)));}
        function recipients(kind){
            return ready.filter(id=>list.find(x=>x.id===id)?.grants?.includes(kind));
        }
        async function update(){
            if(dispose||busy)return;
            const selected=targets().filter(x=>!x.pending),key=range.value;if(!selected.length){ready=[];submit.disabled=true;return;}busy=true;
            try{
                const result=await send('status',{},selected.map(x=>x.id));
                if(dispose||key!==range.value)return;
                status.replaceChildren();ready=[];
                for(const r of result.rows){
                    const info=selected.find(x=>x.id===r.id),line=row(status,'market-item');
                    const text=row(line,'market-main');add(text,'strong',info.name);
                    add(text,'p',!r.connected?'插件未连接':r.listeners+' 人可接收 · '+(r.online??'未知')+' 人在线'+(r.active?' · '+r.started+' 人回报开始播放':''),'market-note');
                    if(r.connected&&r.listeners>0&&!r.active)ready.push(r.id);
                    if(r.active&&labels.stop)button(line,labels.stop,async()=>{await send('stop',{job:r.job},[r.id]);await update();},'market-danger');
                }
                submit.disabled=!ready.length;
            }catch(e){ready=[];submit.disabled=true;note.textContent=e.message;
                if(e.status===403){release();clearInterval(poll);panel.replaceChildren();add(panel,'p','插件或管理权限已变更，请返回市场。');}}
            finally{busy=false;}
        }
        range.onchange=()=>{ready=[];submit.disabled=true;update();};
        async function mic(live,control){
            if(live&&!recipients('live').length)throw Error('没有可接收实时喊话的授权服');
            if(!navigator.mediaDevices?.getUserMedia)throw Error('请在 HTTPS 页面允许麦克风访问');
            const ids=recipients('live'),ctx=new AudioContext(),parts=[];
            let stream,processor,stopped=false,offset=0,timer,chain=Promise.resolve(),session=null;
            range.disabled=true;control.classList.add('active');control.textContent=live?'松开结束':'停止录音';
            const finish=()=>{
                if(stopped)return;stopped=true;stopMic=null;clearTimeout(timer);
                stream?.getTracks().forEach(t=>t.stop());processor?.disconnect();ctx.close().catch(()=>{});
                range.disabled=false;control.classList.remove('active');control.textContent=live?labels.pushToTalk:labels.recorder;
                if(live){chain.then(()=>session&&send('finish',{job:session},ids)).catch(e=>msg(e.message));}
                else if(!dispose&&parts.length){
                    const bytes=new Uint8Array(parts.reduce((n,p)=>n+p.length,0));let cursor=0;
                    for(const p of parts){bytes.set(p,cursor);cursor+=p.length;}preview(bytes.slice(0,960000),'record');
                }
            };
            stopMic=finish;
            try{
                await ctx.resume();stream=await navigator.mediaDevices.getUserMedia({audio:true});
                if(stopped){stream.getTracks().forEach(t=>t.stop());return;}
                if(live){
                    session=(await send('start',{mode:'live'},ids)).job;
                    if(stopped){await send('finish',{job:session},ids);return;}
                }
                timer=setTimeout(finish,live?57000:60000);
                processor=ctx.createScriptProcessor(16384,1,1);
                processor.onaudioprocess=e=>{
                    if(stopped)return;
                    const bytes=samples(e.inputBuffer.getChannelData(0),ctx.sampleRate);
                    if(live){const at=offset;offset+=bytes.length/2;
                        chain=chain.then(()=>send('chunk',{job:session,offset:at,data:encode(bytes)},ids)).catch(err=>{finish();msg(err.message);});}
                    else parts.push(bytes);
                };
                ctx.createMediaStreamSource(stream).connect(processor);processor.connect(ctx.destination);
            }catch(e){finish();throw e;}
        }
        function choose(b){
            stopMic?.();clear();studio.replaceChildren();
            for(const t of tabs.children)t.setAttribute('aria-pressed',String(t.textContent===b.title));
            if(b.type==='audioFile'){
                const input=add(studio,'input');input.type='file';input.accept='audio/*';input.setAttribute('aria-label',b.title);
                add(studio,'p','最多 2 MiB，最长 60 秒。支持 WAV、MP3、M4A 等浏览器可解码的音频。','market-note');
                input.onchange=async()=>{
                    clear();const rev=revision,file=input.files[0];if(!file)return;
                    if(file.size>2097152){msg('文件不能超过 2 MiB');return;}
                    const ctx=new AudioContext();
                    try{const data=await ctx.decodeAudioData(await file.arrayBuffer());
                        if(data.duration>60)throw Error('音频最长 60 秒');
                        if(rev===revision)preview(samples(data.getChannelData(0),data.sampleRate),'file');
                    }catch(e){msg(e.message);}finally{await ctx.close();}
                };
            }else if(b.type==='synthesizer'){
                const box=add(studio,'textarea');box.maxLength=180;box.placeholder='输入要播报的内容，最多 180 字';box.oninput=clear;
                button(studio,'生成语音',async()=>{
                    clear();const rev=revision;
                    const data=await send('prepare',{mode:'speech',text:box.value.trim()});
                    if(rev===revision)preview(Uint8Array.from(atob(data.data),c=>c.charCodeAt(0)),'speech');
                });
            }else if(b.type==='recorder'){
                const c=button(studio,b.title,()=>{if(stopMic)stopMic();else{clear();return mic(false,c);}});
            }else{
                const c=add(studio,'button',b.title,'market-hold');c.type='button';
                c.onpointerdown=e=>{if(stopMic||e.button!==0)return;c.setPointerCapture(e.pointerId);mic(true,c).catch(e=>msg(e.message));};
                c.onlostpointercapture=c.onpointerup=c.onpointercancel=()=>stopMic?.();
                c.onkeydown=e=>{if(e.code==='Space'&&!e.repeat&&!stopMic){e.preventDefault();mic(true,c).catch(e=>msg(e.message));}};
                c.onkeyup=e=>{if(e.code==='Space')stopMic?.();};c.onblur=()=>stopMic?.();
                add(studio,'p','按住即向当前可用目标实时发送，松开结束。最长 57 秒。','market-note');
            }
        }
        const blur=()=>stopMic?.();
        const hidden=()=>{if(document.hidden)blur();};
        document.addEventListener('visibilitychange',hidden);
        window.addEventListener('blur',blur);
        release=()=>{dispose=true;stopMic?.();clear();document.removeEventListener('visibilitychange',hidden);window.removeEventListener('blur',blur);};
        for(const b of modes)button(tabs,b.title,()=>choose(b));
        if(modes.length)choose(modes.find(b=>b.type==='audioFile')||modes[0]);
        else add(right,'p','当前管理组只有查看或停止权限。');
        update();poll=setInterval(update,3000);
    }
    el('voiceShortcut').onclick=()=>{chosen=value('onlineServer');target=chosen;openScreen('market',true);};
    window.addEventListener('pagehide',close);
    return {open,close};
})();
