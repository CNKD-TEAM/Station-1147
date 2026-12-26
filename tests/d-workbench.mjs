// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { dirname } from 'node:path';
import { writeFile } from 'node:fs/promises';
import { setTimeout as delay } from 'node:timers/promises';

const [exe,base,profile]=process.argv.slice(2);
if(!profile||!process.env.STATION_ADMIN_TEST||!process.env.STATION_PLAYER_TEST)throw Error('Missing isolated desktop test inputs');
const debug='http://127.0.0.1:25161';
const app=spawn(exe,[base,'admin'],{cwd:dirname(exe),windowsHide:true,stdio:'ignore',
    env:{...process.env,STATION_APP_DATA:profile,WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS:'--remote-debugging-port=25161'}});
let socket;
async function until(check,label) {
    let last;
    for(let i=0;i<110;i++) {
        try {if(await check())return;}catch(error){last=error}
        await delay(200);
    }
    throw Error('Timed out: '+label+(last?' '+last.message:''));
}
try {
    let page;
    await until(async()=>{
        page=(await (await fetch(debug+'/json')).json()).find(t=>t.type==='page'&&t.url.startsWith(base));
        return !!page;
    },'D workbench connected to HTTPS center');
    socket=new WebSocket(page.webSocketDebuggerUrl);
    await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject});
    const pending=new Map();let sequence=0;
    socket.onmessage=({data})=>{
        const response=JSON.parse(data);
        if(!response.id||!pending.has(response.id))return;
        const wait=pending.get(response.id);pending.delete(response.id);
        if(response.error)wait.reject(Error(response.error.message));else wait.resolve(response.result);
    };
    const call=(method,params)=>new Promise((resolve,reject)=>{
        pending.set(++sequence,{resolve,reject});socket.send(JSON.stringify({id:sequence,method,params}));
    });
    async function evaluate(expression){
        const reply=await call('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
        if(reply.exceptionDetails)throw Error(reply.exceptionDetails.exception?.description||reply.exceptionDetails.text);
        return reply.result.value;
    }
    const node=expression=>evaluate('(()=>{const el=id=>document.getElementById(id);'+expression+'})()');
    async function capture(name) {
        if(!process.env.STATION_UI_SCREENSHOTS)return;
        const png=await call('Page.captureScreenshot',{format:'png'});
        await writeFile(process.env.STATION_UI_SCREENSHOTS+'/'+name+'.png',Buffer.from(png.data,'base64'));
    }
    await until(()=>node("return !!el('enter')&&!!el('identityPanel')"),'administrator document');
    await capture('login');
    await node("el('token').value="+JSON.stringify(process.env.STATION_ADMIN_TEST)+";el('enter').click()");
    await until(()=>node("return !!el('app')&&!el('app').hidden"),'administrator login over trusted HTTPS');
    assert.equal(await node("return !el('identityPanel').hidden"),true);
    assert.equal(await node("return el('platformOnboarding').hidden"),true);
    await node("document.querySelector('#moduleNav [data-open-module=penalties]').click()");
    assert.equal(await node("return el('workspaceTitle').textContent"),'警告与处罚');
    assert.equal(await node("return getComputedStyle(el('identityPanel')).display"),'none');

    await call('Page.navigate',{url:base+'/?scope=platform'});
    await until(()=>node("return location.search==='?scope=platform'&&typeof el('enter')?.onclick==='function'"),'center console document');
    await node("el('token').value="+JSON.stringify(process.env.STATION_ADMIN_TEST)+";el('enter').click()");
    await until(()=>node("return el('status').textContent.includes('中心审核员')"),'owner excluded from center console');
    await node("el('token').value="+JSON.stringify(process.env.STATION_PLATFORM_TEST)+";el('enter').click()");
    await until(()=>node("return !el('consoleContent').hidden&&el('metrics').textContent.includes('纳管逻辑服')"),'platform administrator overview');
    assert.equal(await node("return el('app').hidden"),true);
    await capture('center-dashboard');
    await node("document.querySelector('#moduleNav [data-open-module=fleet]').click()");
    await until(()=>node("return el('fleetRows').textContent.includes('D internal test')"),'platform inventory');
    await call('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:true,screenWidth:390,screenHeight:844});
    assert.equal(await node("return document.documentElement.scrollWidth <= 390"),true);
    await capture('center-mobile');
    await call('Emulation.clearDeviceMetricsOverride',{});

    const enrolled = await evaluate(`(async()=>{
      const body={serverId:crypto.randomUUID(),name:'D onboarding test',game:'classified',ownerName:'D enrolled owner',reason:'isolated test'};
      async function request(url,token,payload) {
        return fetch('/api/'+url,{method:payload?'POST':'GET',headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},body:payload?JSON.stringify(payload):undefined});
      }
      const ownerToken=${JSON.stringify(process.env.STATION_ADMIN_TEST)};
      const platformToken=${JSON.stringify(process.env.STATION_PLATFORM_TEST)};
      const denied=await request('platform/servers',ownerToken,body);
      const registered=await request('platform/servers',platformToken,body);
      if(registered.status!==201)throw Error('Registration failed: '+registered.status);
      const credentials=await registered.json();
      const duplicate=await request('platform/servers',platformToken,body);
      const allowed=await (await request('servers',credentials.ownerToken)).json();
      const deniedInventory=await request('platform/overview',credentials.ownerToken);
      const policy=await fetch('/node/'+body.serverId+'/policy',{headers:{Authorization:'Bearer '+credentials.nodeToken}});
      return {denied:denied.status,duplicate:duplicate.status,deniedInventory:deniedInventory.status,
        policy:policy.status,ownerScoped:allowed.length===1&&allowed[0].id===body.serverId};
    })()`);
    assert.deepEqual(enrolled,{denied:403,duplicate:409,deniedInventory:403,policy:200,ownerScoped:true});

    await call('Page.navigate',{url:base+'/mobile-admin.html'});
    await until(()=>node("return location.pathname==='/mobile-admin.html'&&typeof el('enter')?.onclick==='function'"),'mobile administrator view');
    await node("el('token').value="+JSON.stringify(process.env.STATION_ADMIN_TEST)+";el('enter').click()");
    await until(()=>node("return !!el('panel')&&!el('panel').hidden"),'mobile admin login');
    await node("el('target').value="+JSON.stringify(process.env.STATION_PLAYER_UID)+";el('reason').value='D 内测移动端警告';el('submit').click()");
    await until(()=>node("return el('penalties').textContent.includes('D 内测移动端警告')"),'mobile admin warning through real HTTPS API');
    await node("document.querySelector('[data-section-target=mobileHistory]').click()");
    assert.equal(await node("return !el('mobileHistory').hasAttribute('data-inactive')"),true);

    await call('Page.navigate',{url:base+'/player.html'});
    await until(()=>node("return location.pathname==='/player.html'&&typeof el('login')?.onclick==='function'"),'player view');
    await node("el('token').value="+JSON.stringify(process.env.STATION_PLAYER_TEST)+";el('login').click()");
    await until(()=>node("return !!el('workspace')&&!el('workspace').hidden&&el('history').textContent.includes('D 内测移动端警告')"),'player profile contains new warning');
    await node("document.querySelector('[data-section-target=playerHistory]').click()");
    assert.equal(await node("return !el('playerHistory').hasAttribute('data-inactive')"),true);
    console.log('PASS: HTTPS workbench, role-isolated consoles, node onboarding, mobile warning and private player history.');
}finally{socket?.close();app.kill();}
