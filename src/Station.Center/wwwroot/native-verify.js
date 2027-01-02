// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
(async()=>{
 const element=id=>document.getElementById(id);
 const params=new URLSearchParams(location.search);
 const android=params.get('app')==='android';
 const purpose=android||params.get('app')==='windows'?(params.get('purpose')||'login'):'login';
 const labels=new Map([['login','设备登录'],['sendCode','获取注册验证码'],['signup','注册账号'],
   ['recoverySend','获取重置验证码'],['recoveryReset','重置密码']]);
 const challenge=location.hash.slice(1), state=element('state');
 const headers={'X-Station-Workspace':'1','Content-Type':'application/json'};
 if(!/^[A-F0-9]{64}$/.test(challenge)||!labels.has(purpose))throw Error();
 element('purpose').textContent=labels.get(purpose);
 const response=await fetch('/workspace/site-profile',{headers,credentials:'omit',cache:'no-store'});
 if(!response.ok)throw Error();
 const site=await response.json();
 if(!site.captcha?.ready || !customElements.get('cap-widget'))throw Error();
 const widget=document.createElement('cap-widget');
 widget.setAttribute('data-cap-api-endpoint',site.captcha.endpoint);
 widget.setAttribute('data-cap-lang','zh');
 widget.setAttribute('data-cap-i18n-initial-state','确认您是真人');
 let confirming=false;
 widget.addEventListener('solve',async e=>{
   if(confirming)return;
   confirming=true;
   state.textContent='正在确认…';
   try{
     const r=await fetch('/workspace/native/proof',{method:'POST',headers,credentials:'omit',
       body:JSON.stringify({challenge,purpose,capToken:e.detail.token})});
     if(!r.ok)throw Error();
   }catch{
     confirming=false;
     state.textContent='验证未通过，请刷新后重试。';
     return;
   }
   element('widget').replaceChildren();
   element('title').textContent='验证通过';
   element('hint').hidden=true;
   state.textContent='请返回管理客户端继续操作。';
   try{history.replaceState(null,'',location.pathname);}catch{}
   if(!android)return;
   const link=element('returnApp');
   link.hidden=false;
   state.textContent='正在尝试打开站点 1147。若未自动返回，请点下方按钮或手动切回应用。';
   // Browsers may require a fresh tap after the asynchronous verification.
   try{location.assign(link.href);}catch{}
 });
 widget.addEventListener('error',()=>{if(!confirming)state.textContent='验证服务暂不可用，请刷新重试。';});
 state.textContent='';
 element('widget').append(widget);
})().catch(()=>document.getElementById('state').textContent='请从管理客户端重新发起验证。');
