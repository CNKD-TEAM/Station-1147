// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
// Loaded before both front ends. Only the installed clients opt into this behavior.
(function(){
    'use strict';
    if(!/StationLocal\/(Windows|Android)\b/.test(navigator.userAgent))return;
    window.StationLocal=true;
    const send=window.fetch.bind(window);
    let paused=!navigator.onLine, nextRenewal=0;
    function showOffline(){
        paused=true;
        if(!document.body||document.getElementById('clientOffline'))return;
        const panel=document.createElement('dialog');
        panel.id='clientOffline';
        panel.style.cssText='border:1px solid #8494aa55;padding:24px;max-width:min(370px,80vw);border-radius:18px;background:var(--boot-bg);color:var(--boot-ink)';
        const title=document.createElement('strong'),note=document.createElement('p'),retry=document.createElement('button');
        title.textContent='暂时无法连接中心';
        note.textContent='本地界面已加载。恢复连接后请重新核对名单和操作结果，离线操作不会自动提交。';
        retry.textContent='重新连接';
        retry.className='primary';
        retry.onclick=()=>location.reload();
        panel.append(title,note,retry);
        panel.oncancel=e=>e.preventDefault();
        document.body.append(panel);
        if(panel.showModal)panel.showModal();else panel.setAttribute('open','');
    }
    addEventListener('offline',showOffline);
    addEventListener('pageshow',e=>{if(e.persisted)location.reload();});
    addEventListener('DOMContentLoaded',()=>{
        const remember=document.getElementById('rememberDevice');
        if(remember){
            remember.checked=remember.defaultChecked=true;
            remember.parentElement.lastChild.textContent=' 保留登录，连续 30 天未使用后过期';
        }
        if(paused)showOffline();
    });
    async function renew(){
        if(Date.now()<nextRenewal||paused)return;
        nextRenewal=Date.now()+3600000;
        try{
            await send('/workspace/admin/native-renew',{method:'POST',credentials:'same-origin',headers:{'X-Station-Workspace':'1'}});
        }catch{nextRenewal=0;}
    }
    window.fetch=async(input,init)=>{
        const url=new URL(input instanceof Request?input.url:input,location.href);
        if(url.pathname.startsWith('/downloads/client-update/')||url.origin!==location.origin||!/^\/(workspace|api)\//.test(url.pathname))return send(input,init);
        if(paused){showOffline();throw new TypeError('中心未连接');}
        try{
            const response=await send(input,init);
            if(response.ok&&url.pathname.startsWith('/workspace/admin/'))void renew();
            if(response.status===401&&url.pathname.startsWith('/workspace/admin/')&&location.pathname!=='/workspace.html')location.replace('/workspace.html');
            if([502,503,504].includes(response.status)&&!response.headers.get('content-type')?.includes('application/json'))showOffline();
            return response;
        }catch(e){
            if(e.name!=='AbortError'&&!init?.signal?.aborted)showOffline();
            throw e;
        }
    };
    // The console creates download links from authenticated fetch responses. Only copy
    // their bytes to the Android system file picker after an explicit user save.
    if(window.StationFiles){
        const click=HTMLAnchorElement.prototype.click;
        HTMLAnchorElement.prototype.click=function(){
            if(!this.download||!this.href.startsWith('blob:'+location.origin+'/'))return click.call(this);
            const name=this.download;
            const request=new XMLHttpRequest();
            request.open('GET',this.href,true);
            request.responseType='blob';
            request.onerror=()=>alert('无法读取下载内容，请重试。');
            request.onload=()=>{
                const blob=request.response;
                if(!blob||!blob.size||blob.size>96*1024*1024){alert('请在电脑端下载此文件。');return;}
                const reader=new FileReader();
                let offset=0;
                const write=()=>{
                    if(offset>=blob.size){window.StationFiles.finish();return;}
                    reader.readAsDataURL(blob.slice(offset,offset+196608));
                };
                reader.onload=()=>{
                    if(!window.StationFiles.append(reader.result.split(',')[1])){alert('保存失败，请重试。');return;}
                    offset+=196608;
                    write();
                };
                reader.onerror=()=>window.StationFiles.cancel();
                if(window.StationFiles.begin(name,blob.size))write();else alert('请先完成当前文件的保存。');
            };
            request.send();
        };
    }
})();
