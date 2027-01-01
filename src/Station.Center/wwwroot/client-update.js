// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
(function(){
    const installed='6.4.2';
    const device=/StationLocal\/(Windows|Android)\b/.exec(navigator.userAgent);
    const manual=document.getElementById('versionPanel');
    const web=document.querySelectorAll('[data-release-platform]');
    const make=(tag,label)=>{const node=document.createElement(tag);node.textContent=label;return node;};
    function newer(candidate,base){
        const a=candidate.split('.').map(Number),b=base.split('.').map(Number);
        for(let i=0;i<3;i++)if(a[i]!==b[i])return a[i]>b[i];
        return false;
    }
    async function release(platform){
        const r=await fetch('/downloads/client-update/'+platform,{cache:'no-store',credentials:'omit',redirect:'error',signal:AbortSignal.timeout(12000)});
        if(!r.ok)throw Error('暂时无法获取版本信息，请稍后重试。');
        const data=await r.json();
        const suffix=platform==='windows'?'Windows.exe':'Android.apk';
        if(data.platform!==platform||!/^\d{1,5}\.\d{1,5}\.\d{1,5}$/.test(data.version)||!/^D\.\d+\.\d+(\.\d+)?$/.test(data.tag)
           ||data.tag.slice(2)+(data.tag.split('.').length===3?'.0':'')!==data.version
           ||data.url!=='/downloads/Station-1147-'+data.tag+'-'+suffix
           ||!Number.isSafeInteger(data.size)||data.size<=0||data.size>100663296||!/^[a-f0-9]{64}$/.test(data.sha256))
            throw Error('版本信息不完整，已停止下载。');
        return data;
    }
    const size=bytes=>bytes<1024?bytes+' B':bytes<1048576?(bytes/1024).toFixed(1)+' KiB':(bytes/1048576).toFixed(1)+' MiB';
    for(const item of web)release(item.dataset.releasePlatform).then(info=>{
        item.querySelector('[data-size]').textContent=size(info.size);
        item.querySelector('code').textContent=info.sha256;
    }).catch(()=>{item.querySelector('code').textContent='校验值暂时不可用';});
    if(!device||!window.StationLocal)return;
    const platform=device[1].toLowerCase();
    document.querySelectorAll('[data-client-update]').forEach(n=>n.hidden=false);
    const key='station.update.later.'+platform;
    const current=device[1]+'　·　当前版本 D.'+installed.replace(/\.0$/,'');
    const visited='station.update.shown.'+platform;
    function skip(ver){
        try{return Number(localStorage.getItem(key+'.'+ver))>Date.now()||sessionStorage.getItem(visited)===ver;}catch{return false;}
    }
    async function installAndroid(bytes,info,signal){
        const bridge=window.StationFiles;
        if(!bridge.begin(info.url.split('/').pop(),bytes.length))throw Error('busy');
        try{
            for(let pos=0;pos<bytes.length;pos+=49152){
                if(signal.aborted)throw Error('cancelled');
                const end=Math.min(pos+49152,bytes.length);
                let block='';
                for(let i=pos;i<end;i+=4096)block+=String.fromCharCode(...bytes.subarray(i,Math.min(i+4096,end)));
                if(!bridge.append(btoa(block)))throw Error('write');
                if(pos%393216===0)await new Promise(resolve=>setTimeout(resolve,0));
            }
            if(signal.aborted||!bridge.installUpdate(info.sha256))throw Error('package');
        }catch(error){bridge.cancel();throw error;}
    }
    async function download(info,progress,signal,install){
        const response=await fetch(info.url,{credentials:'omit',redirect:'error',cache:'no-store',signal});
        if(!response.ok||!response.body)throw Error();
        const reader=response.body.getReader(), bytes=new Uint8Array(info.size);
        let n=0;
        for(;;){
            const {done,value}=await reader.read();
            if(done)break;
            if(n+value.byteLength>info.size){await reader.cancel();throw Error();}
            bytes.set(value,n);
            n+=value.byteLength;progress.value=n;
        }
        const digest=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',bytes)),n=>n.toString(16).padStart(2,'0')).join('');
        if(n!==info.size||digest!==info.sha256||signal.aborted)throw Error();
        if(install)return installAndroid(bytes,info,signal);
        const link=document.createElement('a');
        link.download=info.url.split('/').pop();
        link.href=URL.createObjectURL(new Blob([bytes],{type:platform==='android'?'application/vnd.android.package-archive':'application/octet-stream'}));
        link.click();setTimeout(()=>URL.revokeObjectURL(link.href),60000);
    }
    function updateView(host,info){
        const status=make('p',''), footer=make('footer','');
        const canInstall=platform==='android'&&typeof window.StationFiles?.installUpdate==='function';
        const action=make('button',(canInstall?'下载并安装':'下载更新')+' · '+size(info.size));
        const save=make('button','仅保存安装包');
        save.hidden=true;
        action.dataset.downloadUpdate='';
        const progress=make('progress','');
        progress.max=info.size;
        progress.hidden=true;
        const detail=make('details','');
        detail.append(make('summary','SHA-256 校验值'),make('code',info.sha256));
        let controller;
        status.setAttribute('role','status');
        const cancel=make('button',manual?'取消下载':'稍后提醒');
        cancel.hidden=Boolean(manual);
        const later=()=>{
            if(controller){controller.abort();return;}
            if(!manual){
                if(cancel.textContent==='稍后提醒')try{localStorage.setItem(key+'.'+info.version,String(Date.now()+86400000));}catch{}
                host.close();
            }
        };
        cancel.onclick=later;
        if(!manual)host.oncancel=e=>{e.preventDefault();later();};
        const run=async install=>{
            if(controller)return;
            controller=new AbortController();
            const timer=setTimeout(()=>controller?.abort(),120000);
            progress.value=0;progress.hidden=cancel.hidden=false;
            action.disabled=save.disabled=true;cancel.textContent='取消下载';
            status.textContent='正在下载，完成后将核对文件大小和 SHA-256。';
            try{
                await download(info,progress,controller.signal,install);
                status.textContent=install?'校验通过。请在系统页面确认安装。首次更新可能需要允许此来源安装应用。':
                    platform==='android'?'校验通过。请保存 APK，再打开文件确认安装。':'校验通过。请保存新版，退出当前程序后打开新文件。';
                if(!manual)try{sessionStorage.setItem(visited,info.version);}catch{}
                action.textContent=canInstall?'重新下载并安装':'重新下载';
                if(canInstall)save.hidden=false;
            }catch(error){
                status.textContent=controller.signal.aborted?'下载已取消或超时。':
                    error.message==='package'?'安装包的签名或版本不匹配，已停止安装。':
                    error.message==='busy'?'请先完成当前文件的保存，再重试。':'下载或校验失败，未保存文件。请重试。';
            }finally{
                clearTimeout(timer);controller=null;
                progress.hidden=true;action.disabled=save.disabled=false;
                cancel.hidden=Boolean(manual);cancel.textContent=action.textContent.startsWith('重新下载')?'关闭':'稍后提醒';
            }
        };
        action.onclick=()=>run(canInstall);
        save.onclick=()=>run(false);
        footer.append(cancel,action);
        if(canInstall)footer.append(save);
        host.replaceChildren(make('h2','发现新版本 '+info.tag),make('small',current),make('p',info.notes),detail,progress,status,footer);
    }
    async function check(){
        if(manual)manual.replaceChildren(make('small',current),make('p','正在检查更新…'));
        try{
            const info=await release(platform);
            if(newer(info.version,installed)){
                if(manual){updateView(manual,info);return;}
                if(skip(info.version))return;
                const dialog=make('dialog','');
                dialog.className='client-release';
                dialog.setAttribute('aria-label','客户端更新');
                dialog.onclose=()=>dialog.remove();
                updateView(dialog,info);
                const show=()=>{
                    if(document.hidden||document.querySelector('dialog[open]'))return;
                    document.removeEventListener('visibilitychange',show);
                    document.removeEventListener('close',show,true);
                    if(skip(info.version))return;
                    document.body.append(dialog);
                    dialog.showModal();
                    dialog.querySelector('footer button').focus();
                };
                document.addEventListener('visibilitychange',show);
                document.addEventListener('close',show,true);
                show();
                return;
            }
            if(manual)manual.replaceChildren(make('small',current),make('p','当前已是最新版本。'));
        }catch{
            if(manual)manual.replaceChildren(make('small',current),make('p','无法完成版本检查，请检查连接后重试。'));
        }
        if(manual){const retry=make('button','重新检查');retry.onclick=check;manual.append(retry);}
    }
    if(manual&&new URL(location.href).searchParams.get('from')==='login')document.getElementById('updateBack').textContent='← 返回登录';
    check();
})();
