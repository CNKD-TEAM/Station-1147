// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import assert from 'node:assert/strict';
import { spawn, execFileSync } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { dirname } from 'node:path';
import { readFile } from 'node:fs/promises';
import { setTimeout as wait } from 'node:timers/promises';

const [dotnet,assembly,edge,profile]=process.argv.slice(2);
if(!profile||!process.env.STATION_DB)throw Error('Pass dotnet, center DLL, Edge, isolated browser profile; set disposable STATION_DB');
const cli=(...args)=>execFileSync(dotnet,[assembly,...args],{encoding:'utf8',stdio:['ignore','pipe','inherit']}).trim();
cli('migrate');
const serverId=randomUUID();
const credential=cli('provision',serverId,'Identity browser test','Tester','owner','classified');
const nodeKey=cli('node-key',serverId);
const base='http://127.0.0.1:25153';
const server=spawn(dotnet,[assembly,'--urls',base],{cwd:dirname(assembly),windowsHide:true,stdio:'ignore'});
let browser, socket;
async function until(check,title) {
  let failure;
  for(let i=0;i<80;i++) {
    try {if(await check())return;}catch(e){failure=e}
    await wait(200);
  }
  throw Error('Timed out: '+title+(failure?' '+failure.message:''));
}
try {
  await until(async()=>(await fetch(base)).ok,'center');
  const native=await fetch(base+'/node/'+serverId+'/native-group-ids',{method:'POST',headers:{Authorization:'Bearer '+nodeKey,'Content-Type':'application/json'},body:'[]'});
  assert.equal(native.status,204);
  browser=spawn(edge,['--headless=new','--disable-gpu','--no-first-run','--no-default-browser-check',
    '--remote-debugging-port=0','--user-data-dir='+profile,base+'/?scope=server'],{windowsHide:true,stdio:'ignore'});
  let target;
  await until(async()=>{
    const port=Number((await readFile(profile+'/DevToolsActivePort','utf8')).split('\n')[0]);
    target=(await (await fetch('http://127.0.0.1:'+port+'/json')).json()).find(target=>target.url.startsWith(base)&&target.type==='page');
    return !!target;
  },'Edge debug target');
  socket=new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject});
  let sequence=0;const pending=new Map(),errors=[];
  socket.onmessage=({data})=>{
    const message=JSON.parse(data);
    if(message.method==='Runtime.exceptionThrown')errors.push(message.params.exceptionDetails.text);
    if(message.id&&pending.has(message.id)){
      const target=pending.get(message.id);pending.delete(message.id);
      if(message.error)target.reject(Error(message.error.message));else target.resolve(message.result);
    }
  };
  const cdpCall=(method,params={})=>new Promise((resolve,reject)=>{
    pending.set(++sequence,{resolve,reject});socket.send(JSON.stringify({id:sequence,method,params}));
  });
  async function evaluate(expression) {
    const response=await cdpCall('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
    if(response.exceptionDetails)throw Error(response.exceptionDetails.exception?.description||response.exceptionDetails.text);
    return response.result.value;
  }
  await cdpCall('Runtime.enable');
  await cdpCall('Emulation.setFocusEmulationEnabled',{enabled:true});
  await until(()=>evaluate("document.getElementById('identityPanel')!==null&&typeof loadIdentity==='function'"),'identity scripts');
  await evaluate("document.getElementById('token').value="+JSON.stringify(credential)+";document.getElementById('enter').click()");
  await until(()=>evaluate("!document.getElementById('identityPanel').hidden&&document.getElementById('identityTable').childElementCount===147"),'full color table');
  const edit = expression => evaluate('(()=>{const get=id=>document.getElementById(id);'+expression+'})()');
  await until(()=>evaluate("!!document.querySelector('[data-open-module=identities]')"),'identity navigation');
  await edit(`document.querySelector('[data-open-module=identities]').click();
    get('identityPanel').open=true;
    const t=get('personalTitleText'); t.focus(); t.value='[合作伙伴可乐';t.dispatchEvent(new Event('input'));
    t.setSelectionRange(0,5); get('identityTable').querySelector('[aria-label="#33FFFF"]').click();
    t.setSelectionRange(5,t.value.length); get('identityTable').querySelector('[aria-label="#FFFF00"]').click();`);
  const colors=await edit("return Array.from(get('personalTitlePreview').children,x=>[x.textContent,x.style.color])");
  assert.deepEqual(colors,[['[合作伙伴','rgb(51, 255, 255)'],['可乐','rgb(255, 255, 0)']]);
  await edit("get('personalTitleText').setSelectionRange(0,0); get('personalTitleRainbow').click();");
  assert.equal(await edit("return get('personalTitlePreview').children.length"),7);
  await edit("get('personalTitleEnd').focus();get('identityTable').querySelector('[aria-label=\"#FF0088\"]').click()");
  assert.equal(await edit("return get('personalTitleEnd').value"),'#FF0088');
  await edit(`const t=get('personalTitleText');t.setSelectionRange(0,0);
    get('personalTitleGradient').click();get('identityPlayerUid').value='12345';get('identityMemberSave').click();`);
  await until(()=>edit("return get('identityTitleId').value==='1'"),'save personal title');
  assert.equal(await edit("return get('identityEffective').textContent"),'当前继承权限 · 无');
  assert.deepEqual(errors,[]);
  console.log('PASS: real Edge color table, mixed segments, rainbow/gradient preview and saved ID with zero permissions.');
}finally{
  if(socket?.readyState===WebSocket.OPEN)socket.send(JSON.stringify({id:99999,method:'Browser.close'}));
  await wait(300);
  socket?.close();browser?.kill();server.kill();
}

