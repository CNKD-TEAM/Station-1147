// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
(async()=>{
    // Only show destinations authorized by the same overview as the main workspace.
    const response=await fetch('/workspace/admin/overview',{headers:{'X-Station-Workspace':'1'},cache:'no-store'});
    if(!response.ok)return;
    const model=await response.json();
    const side=document.createElement('div');
    side.className='module-side';
    side.innerHTML='<div class="module-top"><a href="/workspace.html"><img width="34" height="34" src="/station-mark.svg" alt="CNKD"> 管理工作台</a><button type="button" aria-expanded="false" aria-controls="module-nav">菜单</button></div><strong></strong><nav id="module-nav" aria-label="管理功能"></nav><a class="module-back" href="/workspace.html">返回工作台</a>';
    side.querySelector('strong').textContent=model.workspace?.name||model.name;
    const nav=side.querySelector('nav'),menu=side.querySelector('button');
    StationPortal.draw(nav,model);
    function toggle(open){
        side.classList.toggle('expanded',open);
        menu.setAttribute('aria-expanded',String(open));
    }
    function update(){
        const area=new URLSearchParams(location.search).get('area');
        const page=location.pathname.endsWith('fleet.html')?(area==='process'?'processDesk':area==='files'?'fileDesk':'fleet'):location.pathname.endsWith('audit.html')?'trace':location.hash.startsWith('#/player')?'directory':'live';
        nav.querySelectorAll('[aria-current]').forEach(a=>a.removeAttribute('aria-current'));
        nav.querySelector('[data-route="'+page+'"]')?.setAttribute('aria-current','page');
        StationPortal.markCurrent(['fileDesk','processDesk'].includes(page)?'fleet':page);
        toggle(false);
    }
    menu.onclick=()=>toggle(!side.classList.contains('expanded'));
    side.onkeydown=e=>{if(e.key==='Escape')toggle(false);};
    nav.onclick=e=>{if(e.target.closest('a'))toggle(false);};
    window.addEventListener('hashchange',update);
    window.addEventListener('station-area',update);
    update();
    document.body.prepend(side);
    document.body.classList.add('station-module');
})().catch(()=>{ /* Original navigation remains available when offline. */ });
