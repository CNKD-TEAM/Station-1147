// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
(async()=>{
 const challenge=location.hash.slice(1), state=document.querySelector('#state');
 const headers={'X-Station-Workspace':'1','Content-Type':'application/json'};
 if(!/^[A-F0-9]{64}$/.test(challenge))throw Error();
 const site=await (await fetch('/workspace/site-profile',{headers})).json();
 if(!site.captcha?.ready || !customElements.get('cap-widget'))throw Error();
 const widget=document.createElement('cap-widget');
 widget.setAttribute('data-cap-api-endpoint',site.captcha.endpoint);
 widget.setAttribute('data-cap-lang','zh');
 widget.setAttribute('data-cap-i18n-initial-state','确认您是真人');
 widget.addEventListener('solve',async e=>{
   state.textContent='正在确认…';
   try{
     const r=await fetch('/workspace/native/proof',{method:'POST',headers,credentials:'omit',body:JSON.stringify({challenge,capToken:e.detail.token})});
     if(!r.ok)throw Error();
     document.querySelector('#widget').replaceChildren();
     state.textContent='验证通过，请返回管理客户端继续登录。';
     history.replaceState(null,'',location.pathname);
   }catch{state.textContent='验证未通过，请刷新后重试。'}
 });
 widget.addEventListener('error',()=>state.textContent='验证服务暂不可用，请刷新重试。');
 state.textContent='';
 document.querySelector('#widget').append(widget);
})().catch(()=>document.querySelector('#state').textContent='请从管理客户端重新发起验证。');
