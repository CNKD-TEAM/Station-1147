// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import {spawn} from 'node:child_process';
import {mkdtemp,readFile} from 'node:fs/promises';
import {join} from 'node:path';
import {tmpdir} from 'node:os';
import {setTimeout as wait} from 'node:timers/promises';
import assert from 'node:assert/strict';
const dir=await mkdtemp(join(tmpdir(),'station-mobile-'));
const app=spawn('C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',['--headless=new','--remote-debugging-port=0','--user-data-dir='+dir,'--disable-gpu','--no-first-run','about:blank'],{windowsHide:true,stdio:'ignore'});
let socket;
try{
 let page;
 for(let i=0;!page&&i<80;i++){
   await wait(200);
   try{const port=Number((await readFile(join(dir,'DevToolsActivePort'),'utf8')).split('\n')[0]);
   page=(await (await fetch('http://127.0.0.1:'+port+'/json')).json()).find(p=>p.url==='about:blank');}catch{}
 }
 socket=new WebSocket(page.webSocketDebuggerUrl);
 await new Promise((ok,err)=>{socket.onopen=ok;socket.onerror=err});
 let id=0;const pending=new Map(),errors=[];
 socket.onmessage=({data})=>{const p=JSON.parse(data);
   if(p.method==='Runtime.exceptionThrown')errors.push(p.params.exceptionDetails.text);
   if(p.id){pending.get(p.id)(p.result);pending.delete(p.id)}};
 const call=(method,params={})=>new Promise(resolve=>{pending.set(++id,resolve);socket.send(JSON.stringify({id,method,params}))});
 await call('Page.enable');await call('Runtime.enable');
 await call('Emulation.setDeviceMetricsOverride',{width:390,height:820,mobile:true,deviceScaleFactor:1});
 await call('Page.addScriptToEvaluateOnNewDocument',{source:"delete AbortSignal.timeout;delete AbortSignal.any;delete Object.hasOwn;delete Crypto.prototype.randomUUID;window.legacy=typeof AbortSignal.timeout==='undefined'"});
 await call('Page.navigate',{url:'https://station.example.org/workspace.html?client=app'});
 let result;
 for(let i=0;i<60;i++){
  await wait(400);
  result=(await call('Runtime.evaluate',{expression:`(async()=>{
    if(!document.querySelector('cap-widget')?.shadowRoot?.querySelector('.captcha'))return null;
    const s=AbortSignal.timeout(10),c=new AbortController(),a=AbortSignal.any([s,c.signal]);
    await new Promise(r=>setTimeout(r,60));
    return {legacy,login:!!document.querySelector('#accountForm')?.offsetWidth,cap:true,timeout:s.aborted&&a.aborted,uuid:crypto.randomUUID().length===36,message:document.querySelector('#authStatus').textContent};
  })()`,returnByValue:true,awaitPromise:true})).result?.value;
  if(result)break;
 }
 console.log(result,errors);
 assert.ok(result?.legacy&&result.login&&result.cap&&result.timeout&&result.uuid&&!result.message&&!errors.length);
}finally{if(socket)socket.close();app.kill()}
