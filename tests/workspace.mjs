// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import assert from 'node:assert/strict';
import net from 'node:net';
import http from 'node:http';
import { randomUUID, X509Certificate, createHash, createHmac } from 'node:crypto';
import { spawn, execFileSync } from 'node:child_process';
import { setTimeout as sleep } from 'node:timers/promises';
import { dirname, join } from 'node:path';
import { mkdir, writeFile, readFile, mkdtemp } from 'node:fs/promises';
import { tmpdir } from 'node:os';

const [base,dotnet,dll,exe,profile,screenshots]=process.argv.slice(2);
const mail=new Map();
const listener=net.createServer(socket=>{
    let buffer='', data='', rcpt='', sending=false;
    const send=message=>socket.write(message+'\r\n');
    send('220 127.0.0.1 local test');
    socket.on('error',()=>{});
    socket.on('data',chunk=>{
        buffer+=chunk;
        let end;
        while((end=buffer.indexOf('\r\n'))!==-1){
            const line=buffer.slice(0,end);buffer=buffer.slice(end+2);
            if(sending){
                if(line!=='.'){data+=line+'\r\n';continue;}
                const [,payload]=data.split('\r\n\r\n');
                const text=data.toLowerCase().includes('transfer-encoding: base64')?Buffer.from(payload,'base64').toString('utf8'):payload;
                const code=text.match(/[0-9A-F]{12}/)?.[0];
                if(code)mail.set(rcpt,code);
                sending=false;send('250 queued');
            }else if(line.startsWith('EHLO'))send('250 127.0.0.1');
            else if(line.startsWith('MAIL FROM'))send('250 accepted');
            else if(line.startsWith('RCPT TO')){
                rcpt=line.match(/<([^>]+)>/)[1].toLowerCase();
                send('250 accepted');
            }else if(line==='DATA'){sending=true;data='';send('354 end with dot');}
            else if(line==='QUIT'){send('221 bye');socket.end();}
            else send('250 accepted');
        }
    });
});
await new Promise((resolve,reject)=>listener.listen(Number(process.env.STATION_TEST_MAIL_PORT||25172),'127.0.0.1',resolve).on('error',reject));

const nonce=randomUUID().slice(0,8);
function client(){
    let cookie;
    async function request(path,data,flags={}){
        const headers={'Content-Type':'application/json'};
        if(!flags.omitHeader)headers['X-Station-Workspace']='1';
        if(cookie)headers.Cookie=cookie;
        if(flags.bearer)headers.Authorization='Bearer '+flags.bearer;
        const response=await fetch(base+path,{method:data===undefined?'GET':'POST',headers,
            body:data===undefined?undefined:JSON.stringify(data)});
        const set=response.headers.getSetCookie().find(line=>line.startsWith('__Host-station1147='));
        if(set){
            assert.match(set,/secure/i);
            assert.match(set,/httponly/i);
            assert.match(set,/samesite=strict/i);
            cookie=set.split(';',1)[0];
        }
        const type=response.headers.get('Content-Type')||'';
        return {status:response.status,body:type.includes('json')?await response.json():await response.arrayBuffer()};
    }
    return request;
}
async function expect(request,path,body,status,flags){
    let result=await request(path,body,flags);
    // Browser and API coverage share the loopback address and its one-minute window.
    if(result.status===429&&status===200&&path==='/workspace/login'&&(exe||process.env.STATION_TEST_MARKET==='1')){
        await sleep(61000);
        result=await request(path,body,flags);
    }
    assert.equal(result.status,status,path+': '+(result.body?.error||''));
    return result.body;
}
async function signup(who,email,password,role='owner',entry){
    const values={email,role,entry};
    const verification=await expect(who,'/workspace/send-code',values,202);
    const code=mail.get(email);
    assert.ok(code,'verification delivered to '+email);
    const data={...values,challenge:verification.challenge,name:'Workspace test',password};
    await expect(who,'/workspace/signup',{...data,code:'000000000000'},400);
    await expect(who,'/workspace/signup',{...data,code},200);
    await expect(who,'/workspace/signup',{...data,code},400);
}
async function checkCaptcha(){
    const secret=process.env.Workspace__Cap__Secret;
    const valid=new Set();
    const token=()=>{const id=randomUUID();valid.add(id);return id;};
    let checks=0;
    const cap=http.createServer(async (request,response)=>{
        const chunks=[];
        for await(const chunk of request)chunks.push(chunk);
        const body=JSON.parse(Buffer.concat(chunks));
        checks++;
        assert.equal(request.method,'POST');
        assert.equal(request.url,'/test/siteverify');
        assert.equal(body.secret,secret);
        if(body.response==='network-failed'){request.socket.destroy();return;}
        const success=valid.delete(body.response);
        const expired=body.response==='expired';
        response.writeHead(success?200:expired?400:404,{'Content-Type':'application/json'});
        response.end(JSON.stringify({success,error:success?undefined:expired?'Token expired':'Token not found'}));
    });
    await new Promise((resolve,reject)=>cap.listen(25174,'127.0.0.1',resolve).on('error',reject));
    try{
        const email='cap-'+nonce+'@example.test';
        const password='Station8';
        const login={email,password,role:'owner'};
        const signupClient=client();
        const entry={email,role:'owner'};
        const status=await expect(signupClient,'/workspace/site-profile',undefined,200);
        assert.equal(status.passwordMinimum,8);
        assert.deepEqual(status.captcha,{ready:true,endpoint:'http://127.0.0.1:25174/test/',login:true,sendCode:true,signup:true});
        assert.ok(!JSON.stringify(status).includes(secret));
        if(process.env.STATION_TEST_NATIVE==='1'){
            await nativeSessions(entry,login,token);
            return;
        }
        const registration={...entry,password,challenge:randomUUID(),code:'111111111111',name:'Captcha verification'};
        for(const [route,data] of [['login',login],['send-code',entry],['signup',registration]]){
            const path='/workspace/'+route;
            const before=checks;
            const missing=await expect(signupClient,path,data,400);
            assert.match(missing.error,/勾选/);
            assert.equal(checks,before);
            const invalid=await expect(signupClient,path,{...data,capToken:'invalid'},400);
            assert.match(invalid.error,/无效/);
            const expired=await expect(signupClient,path,{...data,capToken:'expired'},400);
            assert.match(expired.error,/过期/);
            await expect(signupClient,path,{...data,capToken:'network-failed'},503);
        }
        assert.ok(!mail.has(email));
        const mailToken=token();
        const verification=await expect(signupClient,'/workspace/send-code',{...entry,capToken:mailToken},202);
        assert.ok(mail.has(email));
        await expect(signupClient,'/workspace/send-code',{...entry,capToken:mailToken},400);
        await expect(signupClient,'/workspace/signup',{...entry,challenge:verification.challenge,code:mail.get(email),
            name:'Captcha verification',password,capToken:token()},200);
        const loginToken=token();
        const active=client();
        await expect(active,'/workspace/login',{...login,capToken:loginToken},200);
        await expect(client(),'/workspace/login',{...login,capToken:loginToken},400);
        const emailRecovery='/workspace/recovery/send', resetRoute='/workspace/recovery/reset';
        const nextPassword='Changed-8';
        mail.delete(email);
        await expect(client(),emailRecovery,entry,400);
        await expect(client(),emailRecovery,{...entry,capToken:token()},202);
        const reset={email,password:nextPassword,token:mail.get(email)};
        assert.ok(reset.token,'password recovery code is delivered');
        await expect(client(),resetRoute,reset,400);
        await expect(client(),resetRoute,{...reset,capToken:token()},200);
        await expect(client(),resetRoute,{...reset,capToken:token()},400);
        await expect(active,'/workspace/admin/overview',undefined,401);
        await expect(client(),'/workspace/login',{...login,capToken:token()},401);
        await expect(client(),'/workspace/login',{...login,password:nextPassword,capToken:token()},200);
        const operatorToken=await new Promise((resolve,reject)=>{
            const process=spawn(dotnet,[dll,'workspace-recovery',email]);
            let output='';
            process.stdout.on('data',data=>output+=data);
            process.on('error',reject);
            process.on('exit',code=>code===0?resolve(output.trim()):reject(Error('Recovery tool failed')));
        });
        assert.match(operatorToken,/^[0-9A-F]{64}$/);
        await expect(client(),resetRoute,{email,password,token:operatorToken,capToken:token()},200);
        await expect(client(),resetRoute,{email,password,token:operatorToken,capToken:token()},400);
        console.log('PASS: all three auth routes validate token server-side, including absent, invalid, expired, unavailable, accepted, and replayed; eight-character registration.');
        console.log('PASS: CAPTCHA-protected email and operator recovery, single use, password rotation and session revocation.');
    }finally{await new Promise(resolve=>cap.close(resolve));}
}
async function checkMfa(){
    const email='mfa-'+nonce+'@example.test', password='MfaTest8';
    const account=client(), alternate=client();
    await signup(account,email,password);
    const route='/workspace/admin/mfa';
    assert.deepEqual(await expect(account,route,undefined,200),{available:true,enabled:false});
    await expect(account,route+'/start',{password:'invalid'},403);
    const setup=await expect(account,route+'/start',{password},200);
    let bits='';
    for(const letter of setup.key)bits+='ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(letter).toString(2).padStart(5,'0');
    const secret=Buffer.from(bits.match(/.{8}/g).map(byte=>parseInt(byte,2)));
    const counter=Buffer.alloc(8);
    counter.writeBigUInt64BE(BigInt(Math.floor(Date.now()/30000)));
    const digest=createHmac('sha1',secret).update(counter).digest();
    const otp=String((digest.readUInt32BE(digest[19]&15)&0x7fffffff)%1000000).padStart(6,'0');
    const enabled=await expect(account,route+'/confirm',{otp},200);
    assert.equal(new Set(enabled.backupCodes).size,8);
    const login={email,role:'owner',password};
    assert.equal((await expect(alternate,'/workspace/login',login,401)).mfaRequired,true);
    await expect(alternate,'/workspace/login',{...login,otp},401);
    await expect(alternate,'/workspace/login',{...login,otp:enabled.backupCodes[0]},200);
    await expect(client(),'/workspace/login',{...login,otp:enabled.backupCodes[0]},401);
    await expect(alternate,route+'/disable',{password,otp:enabled.backupCodes[1]},204);
    assert.deepEqual(await expect(alternate,route,undefined,200),{available:true,enabled:false});
    await expect(account,'/workspace/admin/overview',undefined,401);
    await expect(client(),'/workspace/login',login,200);
    console.log('PASS: TOTP enrollment, OTP replay rejection, single-use backup codes, disable and session revocation.');
}
async function checkAdminRecovery(){
    const administrator=client(),target=client(),anonymous=client();
    const adminEmail='reset-admin-'+nonce+'@example.test';
    const targetEmail='reset-target-'+nonce+'@example.test';
    await signup(administrator,adminEmail,password);
    await signup(target,targetEmail,password);
    await new Promise((resolve,reject)=>{
        const child=spawn(dotnet,[dll,'workspace-admin',adminEmail],{stdio:'inherit'});
        child.on('error',reject);
        child.on('exit',code=>code===0?resolve():reject(Error('Administrator promotion failed')));
    });
    await expect(administrator,'/workspace/login',{email:adminEmail,password,role:'platform'},200);
    const directory=await expect(administrator,'/workspace/admin/accounts?q='+encodeURIComponent(targetEmail),undefined,200);
    const id=directory.accounts[0].id;
    const action='/workspace/admin/accounts/'+id+'/password-reset';
    await expect(anonymous,action,{password},401);
    await expect(target,action,{password},403);
    await expect(administrator,action,{password:'bad actor password'},403);
    await expect(administrator,'/workspace/admin/accounts/'+directory.currentAccount+'/password-reset',{password},409);
    const issue=()=>expect(administrator,action,{password},200);
    const first=await issue(), second=await issue();
    const parse=outcome=>{
        assert.equal(outcome.expiresMinutes,120);
        const url=new URL(outcome.resetPath,base);
        assert.equal(url.origin,new URL(base).origin);
        assert.equal(url.searchParams.get('login'),'owner');
        const args=new URLSearchParams(url.hash.slice(1));
        assert.equal(args.get('email'),targetEmail);
        assert.match(args.get('recover'),/^[A-F0-9]{64}$/);
        return args.get('recover');
    };
    const expired=parse(first), token=parse(second), nextPassword='Updated password 8';
    const reset=data=>({email:targetEmail,password:nextPassword,...data});
    await expect(target,'/workspace/admin/overview',undefined,200);
    await expect(anonymous,'/workspace/recovery/reset',reset({token:expired}),400);
    await expect(anonymous,'/workspace/recovery/reset',reset({token,email:adminEmail}),400);
    await expect(anonymous,'/workspace/recovery/reset',reset({token}),200);
    await expect(anonymous,'/workspace/recovery/reset',reset({token}),400);
    await expect(target,'/workspace/admin/overview',undefined,401);
    await expect(target,'/workspace/login',{email:targetEmail,password,role:'owner'},401);
    await expect(target,'/workspace/login',{email:targetEmail,password:nextPassword,role:'owner'},200);
    const audit=await expect(administrator,'/workspace/admin/audit?kind=account.recovery.issue&player='+id,undefined,200);
    assert.equal(audit.rows.length,2);
    assert.ok(audit.rows.every(row=>row.actor===directory.currentAccount&&row.target===id));
    assert.ok(!JSON.stringify(audit).includes(token));
    console.log('PASS: authorized password reset links, fresh admin password, target binding, rotation, replay rejection, session revocation and audit.');
}
async function create(who,name){
    await expect(who,'/workspace/admin/create',{name},200);
    return (await expect(who,'/workspace/admin/overview',undefined,200)).workspace;
}
async function group(who,id,server,permissions){
    return expect(who,'/workspace/admin/group',{id,action:id?'update':'create',name:'Log reviewers',
        servers:[server],permissions},200);
}
const password='test-fixture-9Qk@example';
const owner=client(), other=client(), member=client(), intruder=client();
const first='owner-'+nonce+'@example.test',second='other-'+nonce+'@example.test',staff='staff-'+nonce+'@example.test';
function gameFixture(server,token){
    const authorization={'Authorization':'Bearer '+token};
    const boot=randomUUID(),session=randomUUID(),peer=randomUUID(),point=randomUUID();
    let tick=0;
    const label=text=>Buffer.from(text).toString('base64');
    async function policy(){
        const response=await fetch(base+'/node/'+server+'/policy',{headers:authorization});
        assert.equal(response.status,200);
        return response.text();
    }
    async function report(payload,receipt='',names=['测点员岚','测点员青'],options={}){
        const digest=createHash('sha256').update(payload).digest('hex').toUpperCase();
        const telemetry='station-live-v1\t'+(++tick)+'\t'+(Math.floor(Date.now()/1000)-(options.age||0))+'\t0\t0.9.4\n'+
            (options.leave?'':'P\t31147\t'+(options.session||session)+'\t0\t'+label(names[0])+'\t'+label('入口区')+'\n')+
            'P\t31148\t'+peer+'\t'+(options.unprotected?'0':'1')+'\t'+label(names[1])+'\t'+label('SCP-914')+'\n'+
            'S\tround\tstarted\nS\twarhead\tactive\nS\tdecontamination\tevacuating\nS\tpower\t2\n'+
            'L\t'+point+'\t'+label('轻收容区 · SCP-914')+'\n'+receipt;
        const response=await fetch(base+'/node/'+server+'/ack',{method:'POST',headers:{...authorization,'Content-Type':'application/json'},
            body:JSON.stringify({boot,digest,telemetry})});
        assert.equal(response.status,204,'test node sends roster and locations');
    }
    async function groupIds(){
        const response=await fetch(base+'/node/'+server+'/native-group-ids',{method:'POST',
            headers:{...authorization,'Content-Type':'application/json'},body:JSON.stringify([1,2,105])});
        assert.equal(response.status,204);
    }
    return {point,policy,report,groupIds,session,boot};
}
async function verifyLiveSessions(server,token){
    const fixture=gameFixture(server,token);
    const roster=async()=> (await expect(owner,'/workspace/admin/v2/live',undefined,200)).servers.find(s=>s.id===server);
    const row=async()=> (await roster()).players.find(p=>p.uid==='31147');
    const api='/api/servers/'+server+'/';
    const label=text=>Buffer.from(text).toString('base64');
    const now=Math.floor(Date.now()/1000);
    const events=async entries=>{
        const response=await fetch(base+'/node/'+server+'/events',{
            method:'POST',headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},
            body:JSON.stringify({boot:fixture.boot,events:entries.join('\n')})
        });
        assert.equal(response.status,204);
    };
    const publish=async(options={},more='')=>fixture.report(await fixture.policy(),more,['同名','同名'],options);
    await publish();
    assert.equal((await row()).team,null);
    await events(['E\t1\t'+now+'\tjoin\t31147\t-', 'E\t2\t'+now+'\tteam\t31147\t-\t'+label('设施'),
        'E\t3\t'+now+'\trole\t31147\t-\t'+label('研究员')]);
    assert.equal((await row()).team,'设施');
    assert.equal((await row()).role,'研究员');
    await events(['E\t4\t'+now+'\tteam\t31147\t-\t'+label('混沌')]);
    assert.equal((await row()).team,'混沌');
    const req={kind:'warning',player:'31147',original:'确认同名玩家的本次连接',session:fixture.session,
        boot:fixture.boot,requestId:randomUUID()};
    await expect(owner,api+'penalties',{...req,expectedActor:randomUUID()},409);
    const penalty=await expect(owner,api+'penalties',req,200);
    await expect(owner,api+'penalties',{...req,player:'31148',requestId:randomUUID()},409);
    const peer=(await roster()).players.find(p=>p.uid==='31148');
    const protectedWarning=await expect(owner,api+'penalties',{...req,player:'31148',session:peer.session,requestId:randomUUID()},200);
    assert.ok(protectedWarning.id,'owner may moderate a native administrator in the active session');
    await publish({leave:true});
    assert.equal(await row(),undefined);
    await expect(owner,api+'penalties',{...req,requestId:randomUUID()},409);
    const session=randomUUID();
    await publish({session});
    assert.equal((await row()).team,null,'old team must not follow the UID to the new session');
    assert.equal((await row()).role,null);
    assert.equal((await expect(owner,api+'penalties',req,200)).id,penalty.id,'retry does not warn twice');
    await expect(owner,api+'live',{...req,kind:'kick',message:'stale',requestId:randomUUID()},409);
    await expect(owner,api+'live',{...req,kind:'kick',message:'old boot',session,boot:randomUUID(),requestId:randomUUID()},409);
    await publish({session},'P\t31147\t'+randomUUID()+'\t0\t'+label('重连中')+'\n');
    assert.equal((await row()).ambiguous,true);
    await expect(owner,api+'penalties',{...req,session,requestId:randomUUID()},409);
    await publish({session,age:18});
    await sleep(2200);
    const expired=await roster();
    assert.equal(expired.ttl,0);
    assert.equal(expired.players.length,0);
    await expect(owner,api+'penalties',{...req,session,requestId:randomUUID()},409);
    const crowd=Array.from({length:254},(_,i)=>'P\t'+(80000+i)+'\t'+randomUUID()+'\t0\t'+label('同名')+'\n').join('');
    await publish({session},crowd);
    await publish({session},crowd);
    const samples=[];
    for(let n=0;n<20;n++){
        const start=performance.now();
        const full=await roster();
        samples.push(performance.now()-start);
        assert.equal(full.players.length,256);
        assert.equal(new Set(full.players.map(p=>p.session)).size,256);
    }
    console.log('V2 local 256-player roster, 20 reads, HTTP p95 (ms): '+Math.ceil(samples.sort((a,b)=>a-b)[18]));
    console.log('PASS: V2 join, delayed events, team changes, same names, protected players, departure, reconnect, duplicate sessions, boot checks, stale data and idempotent warnings.');
}
async function verifyFleet(central,local,foreign,staffId,staffEmail){
    const path='/workspace/admin/v2/fleet';
    const id=randomUUID();
    const bundle=await expect(local,'/workspace/admin/server',{serverId:id,name:'临时运维验收',game:'classified'},201);
    await expect(local,'/workspace/admin/server',{serverId:randomUUID(),name:'临时运维验收',game:'classified'},409);
    const view=who=>expect(who,path,undefined,200);
    const item=async who=>(await view(who)).rows.find(s=>s.id===id);
    const body=async (who,action,extra={})=>{
        const data=await view(who);
        const row=data.rows.find(s=>s.id===id);
        return {action,actor:data.actor,revision:row?.revision??0,credentialRevision:row?.credential_revision??0,everConnected:row?.ever_connected,requestId:randomUUID(),...extra};
    };
    const send=async(who,action,extra={},status=200)=>expect(who,path+'/'+id,await body(who,action,extra),status);
    const token=secret=>({Authorization:'Bearer '+secret});
    const node=base+'/node/'+id+'/';
    await send(foreign,'remove',{},403);
    const req=await body(local,'remove');
    await expect(local,path+'/'+id,req,200);
    assert.ok((await expect(local,path+'/'+id,req,200)).repeat);
    assert.equal((await fetch(node+'policy',{headers:token(bundle.nodeToken)})).status,401);
    assert.ok(!(await expect(local,'/workspace/admin/overview',undefined,200)).servers.some(s=>s.id===id));
    await send(local,'restore');
    const restored=await item(local);
    assert.ok(restored.maintenance&&!restored.issued&&restored.desired_process==='stopped');
    const credential='/workspace/admin/nodes/'+id+'/credential';
    const next=await expect(local,credential,{action:'rotate',revision:restored.credential_revision},200);
    const headers={...token(next.nodeToken),'Content-Type':'application/json','X-Station-Process-Owner':'managed'};
    const policy=await fetch(node+'policy',{headers});
    assert.equal(policy.status,200);
    const nodeUrl=path+'/'+id+'/node-package';
    const release=await view(local);
    assert.match(release.nodeLatest,/^\d+\.\d+\.\d+$/);
    assert.equal((await item(local)).node_version,null);
    for(const user of [local,central,foreign]){
        const actor=(await view(user)).actor;
        const bytes=await expect(user,nodeUrl,{actor,version:release.nodeLatest},user===foreign?403:200);
        if(user===foreign)continue;
        const archive=Buffer.from(bytes);
        for(const file of ['Station/Station.Node.exe','Station/ServiceSetup.ps1'])assert.ok(archive.includes(file));
        for(const file of ['server.json','server.token','Plugins/'])assert.ok(!archive.includes(file));
    }
    await expect(local,nodeUrl,{actor:release.actor,version:'0.0.0'},409);
    for(const [version,expected] of [['5.18.4','5.18.4'],['bad',null],['5.18.3','5.18.3'],['',null]]){
        const check=await fetch(node+'policy',{headers:version?{...headers,'X-Station-Node-Version':version}:headers});
        assert.equal(check.status,200);
        await check.arrayBuffer();
        assert.equal((await item(local)).node_version,expected);
    }
    console.log('PASS: separate node release, owner and platform downloads, tenant isolation and legacy heartbeats.');
    const post=async(status,revision)=>assert.equal((await fetch(node+'process',{method:'POST',headers,body:JSON.stringify({status,revision})})).status,204);
    await post('stopped',(await item(local)).revision);
    await send(local,'end');
    if(release.nodeDigest){
        const update=path+'/'+id+'/node-update';
        const current='5.18.3';
        const detail={actor:release.actor,current,version:release.nodeLatest,digest:release.nodeDigest};
        const capable={...headers,'X-Station-Node-Version':current,'X-Station-Node-Updater':'1'};
        const poll=extras=>fetch(node+'policy',{headers:{...capable,...extras}});
        await expect(local,update,detail,409);
        await poll();
        await post('stopped',(await item(local)).revision);
        await expect(foreign,update,{...detail,actor:(await view(foreign)).actor},403);
        await expect(local,update,detail,200);
        await expect(local,update,detail,409);
        await send(local,'start',{},409);
        const job=(await poll()).headers.get('x-station-node-job');
        assert.match(job,/^[0-9a-f]{32}$/);
        assert.equal((await poll({'X-Station-Node-Download':'bad'})).status,409);
        const packet=await poll({'X-Station-Node-Download':job});
        assert.ok(packet.headers.get('x-station-node-signature'));
        assert.deepEqual(Buffer.from(await packet.arrayBuffer()),await readFile(join(process.env.Workspace__DeploymentDirectory,'Station.Node.exe')));
        await poll({'X-Station-Node-Version':release.nodeLatest,'X-Station-Node-Trial':'1'});
        assert.equal((await item(local)).node_job,'installing');
        assert.notEqual((await view(central)).pilot?.node,id);
        await poll({'X-Station-Node-Version':release.nodeLatest});
        assert.equal((await item(local)).node_job,'verified');
        assert.equal((await view(central)).pilot.node,id);
        await expect(local,update,detail,409);
        console.log('PASS: one-click node update authorized, signed binary, duplicate protection and version confirmation.');
    }
    await send(local,'handover',{},409);
    await post('untracked_process',(await item(local)).revision);
    await send(foreign,'handover',{},403);
    await send(local,'start',{},409);
    const planned=await send(local,'handover');
    const command=await (await fetch(node+'process',{headers})).json();
    assert.equal(command.desired,'running');
    assert.equal(command.reset,true);
    assert.equal(command.terminate,null);
    await send(local,'handover',{},409);
    await post('untracked_process',planned.revision);
    await send(local,'stop');
    await post('stopped',(await item(local)).revision);
    console.log('PASS: untracked game handover waits for local exit, cannot target a PID, can be cancelled and is owner scoped.');
    await send(local,'start');
    await post('running',(await item(local)).revision);
    await send(local,'remove',{},409);
    const reboot=async at=>assert.equal((await fetch(node+'boot',{method:'POST',headers,body:JSON.stringify({at})})).status,204);
    await reboot(100);
    assert.equal((await item(local)).desired_process,'stopped');
    await post('stopped',(await item(local)).revision);
    await send(local,'bootOn');
    await send(local,'start');
    await reboot(101);
    assert.equal((await item(local)).desired_process,'running');
    const revAfterBoot=(await item(local)).revision;
    await reboot(101);
    assert.equal((await item(local)).revision,revAfterBoot);
    const sid=randomUUID().replaceAll('-','');
    assert.equal((await fetch(node+'process',{method:'POST',headers,body:JSON.stringify({status:'running',revision:revAfterBoot,session:sid,pid:4242,elevated:false,service:true})})).status,204);
    await send(local,'terminate',{session:'f'.repeat(32)},409);
    await send(local,'terminate',{session:sid});
    assert.equal((await (await fetch(node+'process',{headers})).json()).terminate,sid);
    await reboot(102);
    assert.equal((await item(local)).desired_process,'stopped');
    await post('stopped',(await item(local)).revision);
    await send(local,'start');
    await post('running',(await item(local)).revision);
    await expect(local,path+'/'+id+'/desk',await body(local,'processes'),403);
    await expect(local,path+'/'+id+'/desk',await body(local,'read',{path:'../other.ini'}),400);
    await expect(local,path+'/'+id+'/desk',await body(local,'read',{path:'Station/direct.txt'}),400);
    await expect(local,path+'/'+id+'/desk',await body(local,'read',{path:'admins.ini'}),400);
    console.log('PASS: boot resume on/off, manual stop survives boot, stale process guard, host view and file access isolation.');
    await send(local,'pause');
    assert.equal((await (await fetch(node+'process',{headers})).json()).paused,true);
    await send(local,'resume');
    await send(local,'restart',{},409);
    const previousPolicy=await fetch(node+'policy',{headers});
    const sendReceipt=(digest,h=headers)=>fetch(node+'ack',{method:'POST',headers:h,body:JSON.stringify({boot:randomUUID(),digest})});
    const prevDigest=previousPolicy.headers.get('X-Station-Digest');
    await previousPolicy.text();
    await send(central,'sync');
    const obsolete=await sendReceipt(prevDigest);
    assert.equal(obsolete.status,202);
    assert.equal(obsolete.headers.get('X-Station-Policy'),'superseded');
    assert.equal((await obsolete.json()).confirmed,false);
    assert.equal((await sendReceipt('0'.repeat(64))).status,403);
    assert.equal((await sendReceipt(prevDigest,{...headers,...token(bundle.nodeToken)})).status,403);
    console.log('PASS: superseded policy receipts cannot confirm synchronization, unknown digests and revoked credentials stay rejected.');
    await send(central,'sync',{},409);
    assert.equal((await item(local)).refresh_confirmed,null);
    const refreshed=await fetch(node+'policy',{headers});
    const digest=createHash('sha256').update(await refreshed.text()).digest('hex').toUpperCase();
    const telemetry='station-live-v1\t1\t'+Math.floor(Date.now()/1000)+'\t0\t0.9.5\n';
    assert.equal((await fetch(node+'ack',{method:'POST',headers,body:JSON.stringify({boot:randomUUID(),digest,telemetry})})).status,204);
    assert.ok((await item(local)).refresh_confirmed);
    const stop=await send(local,'restart');
    assert.ok(stop.restart_pending);
    await post('stopped',stop.revision);
    assert.equal((await item(local)).desired_process,'running');
    await send(central,'lock');
    await send(local,'start',{},403);
    await send(local,'remove',{},403);
    await send(local,'unlock',{},403);
    await expect(local,'/api/servers/'+id+'/process',{desired:'running'},403);
    assert.equal(await item(local),undefined);
    await send(local,'appeal',{description:'申请复核'},403);
    await expect(local,'/workspace/admin/nodes/'+id+'/credential',undefined,403);
    await send(central,'unlock');
    await send(central,'grant',{account:staffId,duty:'observer'});
    const agent=client();
    await expect(agent,'/workspace/login',{email:staffEmail,password,role:'platform'},200);
    assert.deepEqual((await view(agent)).rows.map(s=>s.id),[id]);
    await send(agent,'stop',{},403);
    const team={id:randomUUID(),actor:(await view(central)).actor,action:'save',version:0,duty:'operator',name:'北区运维'+id.slice(0,8),servers:[id],members:[staffId]};
    await expect(local,path+'/teams',team,403);
    await expect(central,path+'/teams',team,200);
    assert.equal((await item(agent)).duty,'operator');
    await expect(central,path+'/teams',team,409);
    await expect(central,path+'/teams',{...team,version:1,duty:'supervisor'},200);
    assert.equal((await item(agent)).duty,'supervisor');
    {
        const route='/workspace/admin/community',chat='/bot/v1/query';
        const read=(who,v,status=200)=>expect(who,route+'?server='+id+'&view='+v,undefined,status);
        const change=(who,action,args,status=200)=>expect(who,route,{server:id,action,...args},status);
        assert.ok((await expect(agent,'/workspace/admin/overview',undefined,200)).duties.some(x=>x.id===id&&x.duty==='supervisor'));
        await read(agent,'keys',403);
        await read(foreign,'rank',403);
        const player='848484';
        await change(local,'track',{player,label:'test-admin'});
        assert.equal((await read(local,'rank'))[0].uid,player);
        const bot=client();
        await change(central,'key.create',{},403);
        const {key}=await change(local,'key.create',{});
        const flags={bearer:key};
        assert.ok(key.startsWith('owner_'));
        await change(local,'key.create',{},409);
        const item=(await read(local,'keys'))[0];
        assert.equal(item.suffix,key.slice(-6));
        assert.ok((await expect(bot,chat,{command:'servers'},200,flags)).servers.some(s=>s.id===id));
        await expect(bot,chat,{command:'status',server:randomUUID()},404,flags);
        await expect(bot,chat,{command:'status',server:id},200,flags);
        assert.equal((await expect(bot,chat,{command:'rank',server:id,days:11},200,flags)).rows[0].label,'test-admin');
        const reset=await change(local,'key.reset',{key:item.id});
        await expect(bot,chat,{command:'servers'},401,flags);
        await change(local,'key.revoke',{key:reset.id});
        await expect(bot,chat,{command:'servers'},401,{bearer:reset.key});
        await change(local,'untrack',{player});
        const ban={player,reason:'test',duration:'1d30h',requestId:randomUUID()};
        await change(agent,'ban.create',ban,403);
        await change(central,'ban.create',ban);
        const b=(await read(local,'bans&status=active&q='+player)).rows[0];
        assert.equal(Date.parse(b.expires)-Date.parse(b.at),54*3600000);
        await change(central,'ban.revoke',{player,reason:'test',penaltyId:b.id});
        assert.ok((await read(central,'bans&status=revoked')).rows[0].revoker_name);
        const team=await expect(local,'/workspace/admin/group',{action:'create',name:'Community',priority:22,servers:[id],permissions:['penalty.read']},200);
        const workspace=(await read(central,'spaces')).find(s=>s.team===team.id).id;
        const invite={workspace,action:'assign',group:team.id,email:randomUUID()+'@example.test'};
        await expect(central,'/workspace/admin/member',invite,200);
        await expect(central,'/workspace/admin/member',invite,409);
        await expect(local,'/workspace/admin/member',{...invite,action:'revoke'},200);
        await expect(local,'/workspace/admin/group',{action:'delete',id:team.id},200);
        console.log('PASS: ops landing, center invites, local bans, staff leaderboard, bot scope and revocation.');
    }
    await send(agent,'review',{appeal:randomUUID(),decision:'approve',comment:'无效工单'},409);
    const unlocked=await item(local);
    assert.ok(!unlocked.center_locked&&unlocked.desired_process==='stopped');
    await expect(central,path+'/teams',{...team,action:'delete',version:2},200);
    assert.equal((await item(agent)).duty,'observer');
    await send(central,'grant',{account:staffId,duty:'remove'});
    console.log('PASS: scoped operations team grants, optimistic updates, immediate downgrade and team deletion.');
    await post('stopped',(await item(local)).revision);
    await send(central,'remove');
    await send(local,'restore',{},403);
    await send(central,'restore');
    const destination=(await view(foreign)).rows[0].space;
    const provisioned=randomUUID();
    const created=await expect(central,'/workspace/admin/server',{serverId:provisioned,name:'中心代建',workspace:destination,game:'classified'},201);
    assert.ok(!created.nodeToken);
    await expect(central,'/workspace/admin/server/'+provisioned+'/name',{previousName:'中心代建',name:'中心代管'},200);
    const provision=(await view(foreign)).rows.find(s=>s.id===provisioned);
    assert.ok(provision.maintenance&&!provision.issued&&provision.name==='中心代管');
    await expect(central,path+'/'+provisioned,{actor:team.actor,action:'remove',revision:provision.revision,credentialRevision:provision.credential_revision,everConnected:false,requestId:randomUUID()},200);
    await send(local,'transfer',{destination},403);
    await send(central,'transfer',{destination});
    const successor=(await item(central)).successor_id;
    const incoming=(await view(foreign)).rows.find(s=>s.id===successor);
    assert.ok(incoming&&incoming.maintenance&&!incoming.issued&&!incoming.ever_connected);
    assert.ok(!(await view(local)).rows.some(s=>s.id===successor));
    await send(central,'restore',{},409);
    await expect(foreign,path+'/'+successor,{actor:(await view(foreign)).actor,action:'remove',revision:incoming.revision,credentialRevision:incoming.credential_revision,everConnected:false,requestId:randomUUID()},200);
    console.log('PASS: duplicate name rejection, platform transfer, separate identity and maintenance without inherited credentials.');
    assert.equal((await fetch(node+'policy',{headers})).status,401);
    console.log('PASS: V2 owner and center recycle, idempotency, revoked packages, managed start, pause, restart handshake, center lock, scoped operator and invalid review rejection.');
}
async function browserCheck(fixture,checkCapLayout=false,inviteCode) {
    const testCertificate=new X509Certificate(await readFile(process.env.NODE_EXTRA_CA_CERTS));
    const testPin=createHash('sha256').update(testCertificate.publicKey.export({type:'spki',format:'der'})).digest('base64');
    const browser=process.env.STATION_TEST_BROWSER==='1';
    const args=browser?['--headless=new','--remote-debugging-port=0','--user-data-dir='+profile,
        '--ignore-certificate-errors-spki-list='+testPin,'--disable-gpu','--no-first-run','--window-size=1440,1024',base+'/workspace.html']:[base,'workspace'];
    const desktop=spawn(exe,args,{cwd:dirname(exe),windowsHide:true,stdio:'ignore',
        env:{...process.env,STATION_APP_DATA:profile,
            WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS:'--remote-debugging-port=25173 --ignore-certificate-errors-spki-list='+testPin}});
    let socket;
    async function retry(check,label) {
        for(let attempt=0;attempt<100;attempt++){
            try{if(await check())return;}catch{}
            await sleep(150);
        }
        throw Error('Browser check timed out at '+label);
    }
    try {
        let page;
        await retry(async()=>{
            const port=browser?Number((await readFile(join(profile,'DevToolsActivePort'),'utf8')).split('\n')[0]):25173;
            const pages=await (await fetch('http://127.0.0.1:'+port+'/json')).json();
            page=pages.find(item=>item.url.startsWith(base+'/workspace.html'+(browser?'':'?client=app')));
            return !!page;
        },'Windows navigation');
        socket=new WebSocket(page.webSocketDebuggerUrl);
        await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject;});
        let sequence=0;
        const pending=new Map();
        socket.onmessage=({data})=>{
            const packet=JSON.parse(data);
            const wait=pending.get(packet.id);
            if(!wait)return;
            pending.delete(packet.id);
            if(packet.error)wait.reject(Error(packet.error.message));else wait.resolve(packet.result);
        };
        const cdp=(method,params={})=>new Promise((resolve,reject)=>{
            pending.set(++sequence,{resolve,reject});
            socket.send(JSON.stringify({id:sequence,method,params}));
        });
        async function run(code){
            const {result,exceptionDetails}=await cdp('Runtime.evaluate',{expression:"(()=>{const $=id=>document.getElementById(id);"+code+"})()",returnByValue:true});
            if(exceptionDetails)throw Error(exceptionDetails.exception?.description||exceptionDetails.text);
            return result.value;
        }
        async function capture(name) {
            if(!screenshots)return;
            const {data}=await cdp('Page.captureScreenshot',{format:'png'});
            await writeFile(screenshots+'/'+name+'.png',Buffer.from(data,'base64'));
        }
        if(browser){
            await cdp('Page.enable');
            // Exercise day -> night -> day independently of the operating system theme.
            await cdp('Emulation.setEmulatedMedia',{features:[{name:'prefers-color-scheme',value:'light'}]});
            await cdp('Emulation.setFocusEmulationEnabled',{enabled:true});
            await cdp('Page.addScriptToEvaluateOnNewDocument',{source:"delete AbortSignal.timeout;delete AbortSignal.any;delete Crypto.prototype.randomUUID;delete Object.hasOwn;window.oldWebView=true;"});
            await cdp('Page.reload',{ignoreCache:true});
            await retry(()=>run("return window.oldWebView&&typeof AbortSignal.timeout==='function'&&typeof AbortSignal.any==='function'"),'Android timeout compatibility');
        }
        await retry(()=>run("return !$('signIn').hidden&&!$('accountForm').hidden"),'direct account login');
        if(checkCapLayout){
            await retry(()=>run("return !!$('capMount').querySelector('cap-widget')?.shadowRoot?.querySelector('.captcha')"),'standard Cap widget');
            const aligned="return Math.abs($('capMount').querySelector('cap-widget').shadowRoot.querySelector('.captcha').getBoundingClientRect().width-$('email').getBoundingClientRect().width)<=2";
            assert.equal(await run(aligned),true,'wide layout aligns CAPTCHA and input');
            await cdp('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:true,screenWidth:390,screenHeight:844});
            assert.equal(await run(aligned),true,'mobile layout aligns CAPTCHA and input');
            await capture('workspace-cap-mobile');
            await run("$('forgotPassword').click()");
            assert.equal(await run("return !$('recoveryCodePanel').hidden&&$('submitAccount').textContent==='重设密码'"),true);
            console.log('PASS: actual Cap component width matches login inputs on desktop and mobile.');
            return;
        }
        await retry(()=>run("return !!window.StationPortal && document.querySelector('#signIn .wordmark')?.offsetWidth>0 && $('submitAccount')?.offsetWidth>0 && typeof showTitleRows==='function'"),'portal login and title resources');
        await capture('workspace-entry');
        if(browser&&process.env.STATION_VERIFY_DOWNLOADS==='1'){
            await run("document.querySelector('#signIn [data-download] a').click()");
            await retry(()=>run("return document.querySelectorAll('a.download[download]').length===2"),'download landing page');
            await capture('workspace-downloads');
            await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:840,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:840});
            assert.ok(await run("return document.documentElement.scrollWidth<=360 && Array.from(document.querySelectorAll('a.download')).every(link=>link.offsetWidth>200)"));
            await capture('workspace-downloads-mobile');
            await cdp('Emulation.clearDeviceMetricsOverride');
            await run("document.querySelector('header a[href^=\"/workspace.html\"]').click()");
            await retry(()=>run("return !!$('accountForm')&&!$('accountForm').hidden"),'return from downloads');
        }
        if(inviteCode){
            await cdp('Page.navigate',{url:base+'/workspace.html?login=member&owner='+encodeURIComponent(inviteCode)});
            await retry(()=>run("return $('entryCode')?.value==="+JSON.stringify(inviteCode)),'member invite deep link');
        }
        await run("$('memberEntry').click();$('email').value="+JSON.stringify(staff)+";$('password').value="+JSON.stringify(password)+";$('accountForm').requestSubmit()");
        await retry(()=>run("return !$('console').hidden&&$('contextName').textContent==='南区运行组'"),'member login');
        assert.equal(await run("return $('contextRole').textContent"),'管理成员');
        assert.equal(await run("return new URL(location.href).searchParams.get('owner')"),null);
        assert.equal(await run("return document.querySelector('[data-page=team]')===null"),true);
        await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:800,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:800});
        await run("$('mobileMenu').click()");
        assert.equal(await run("return $('mobileMenu').getAttribute('aria-expanded')==='true'&&$('nav').getBoundingClientRect().width>0"),true);
        await capture('member-mobile-menu');
        await cdp('Emulation.setDeviceMetricsOverride',{width:320,height:800,deviceScaleFactor:1,mobile:true,screenWidth:320,screenHeight:800});
        assert.equal(await run('return document.documentElement.scrollWidth<=320'),true);
        await run("document.querySelector('[data-page=servers]').click()");
        assert.equal(await run("return $('mobileMenu').getAttribute('aria-expanded')==='false'&&$('title').textContent==='游戏服'"),true);
        await cdp('Emulation.clearDeviceMetricsOverride');
        await run("$('logout').click()");
        await retry(()=>run("return !$('signIn').hidden&&!$('accountForm').hidden"),'logout');
        await run("$('ownerEntry').click();$('email').value="+JSON.stringify(first)+";$('password').value="+JSON.stringify(password)+";$('accountForm').requestSubmit()");
        await retry(()=>run("return !$('console').hidden&&$('contextName').textContent==='北区运行组'"),'platform owner login');
        assert.equal(await run("return $('contextRole').textContent"),'服主');
        await retry(()=>run("return !$('ownerSetup').hidden&&$('ownerSteps').textContent.includes('确认节点和插件上线')"),'connection checklist');
        await retry(()=>run("return !!document.querySelector('#attentionRows a[href*=fleet]') && [...document.querySelectorAll('#quickGrid .quick-link strong')].some(t=>t.textContent==='实时玩家')"),'owner shortcuts');
        await run("const box=document.querySelector('#nav .menu-search');if(!box.offsetWidth)$('mobileMenu').click();box.value='回收站';box.dispatchEvent(new Event('input'))");
        assert.equal(await run("return $('openFleet').offsetWidth>0 && document.querySelector('[data-page=team]').hidden"),true);
        await run("const box=document.querySelector('#nav .menu-search');box.value='';box.dispatchEvent(new Event('input'));box.blur();if($('mobileMenu').getAttribute('aria-expanded')==='true')$('mobileMenu').click()");
        await capture('owner-setup');
        await run("document.querySelector('.nav-tools button[title]').click();let q=document.querySelector('.finder input');q.value='机房 A';q.dispatchEvent(new Event('input'))");
        assert.ok(await run("return document.querySelector('.finder[open] .find-results button')?.textContent.includes('机房 A')"));
        await capture('quick-find');
        await run("document.querySelector('.finder').close()");
        async function changeTheme(side,theme,shot){
            const previous=await run("return getComputedStyle(document.querySelector('"+side+"')).backgroundColor");
            await run("document.querySelector('.nav-tools button').click()");
            if(shot&&await run("return !!document.startViewTransition&&!matchMedia('(prefers-reduced-motion: reduce)').matches")){
                await retry(()=>run("const a=document.getAnimations().find(x=>x.animationName==='reveal-theme');if(!a)return false;a.pause();a.currentTime=135;window.testReveal=a;return true"),'left bottom transition');
                await capture(shot);
                await run("window.testReveal.play()");
            }
            await retry(()=>run("return document.documentElement.dataset.theme==='"+theme+"'&&!document.documentElement.classList.contains('theme-reveal')"),'theme finished '+theme);
            assert.notEqual(await run("return getComputedStyle(document.querySelector('"+side+"')).backgroundColor"),previous);
        }
        await capture('owner-day');
        await changeTheme('.side','night','theme-reveal');
        await capture('owner-night');
        await changeTheme('.side','day');
        await run("document.querySelector('[data-page=servers]').click();$('serverRows').querySelector('button').click()");
        assert.equal(await run("return $('instanceStatusDetails').textContent.includes('等待插件加载')"),true);
        assert.equal(await run("return $('nodeUpdateDownload').offsetWidth>0&&$('nodeUpdateState').textContent.includes('扫描回报')"),true);
        await capture('owner-update');
        assert.ok(await run("return new URL($('instanceFleet').href).searchParams.get('server')===new URL(location.href).searchParams.get('server') && !!new URL(location.href).searchParams.get('server')"));
        await run("$('connectionFilter').value='offline';$('connectionFilter').dispatchEvent(new Event('change'))");
        assert.ok(await run("return $('instanceStatus').hidden && !$('serverRows').querySelector('button')"));
        await run("$('resetDirectory').click()");
        await run("$('serverRows').querySelectorAll('button')[1].click()");
        assert.equal(await run("return !$('deployment').hidden&&$('packageTitle').textContent.includes('机房 A')&&$('downloadFiles').offsetWidth>0"),true);
        if(process.env.STATION_TEST_PLUGIN_VERSION)assert.ok((await run("return $('packageHint').textContent")).includes('v'+process.env.STATION_TEST_PLUGIN_VERSION));
        await capture('owner-package');
        await run("$('packageMode').value='platform';$('packageMode').dispatchEvent(new Event('change'));$('packagePort').value='9901';$('saveDeployment').click()");
        await retry(()=>run("return $('packageNotice').textContent.includes('已保存')"),'save preferred deployment');
        await run("$('clearNode').click();$('openInstancePackage').click()");
        assert.ok(await run("return $('packageMode').value==='platform'&&$('packagePort').value==='9901'"));
        assert.equal(await run("return !$('deployment').hidden&&$('downloadNode').textContent.includes('新凭据')"),true);
        await run("$('clearNode').click()");
        await run("$('openNative').click()");
        await retry(()=>run("return !$('nativeMigration').hidden&&$('nativeBody').textContent.includes('导入历史与撤回')"),'native preview');
        assert.equal(await run("return $('nativeBody').textContent.includes('同一 UID 对应多个组')"),true);
        await capture('owner-native');
        await run("$('nativeClose').click()");
        await run("$('openInstanceTools').click()");
        await retry(()=>run("return $('operationContent').textContent.includes('更换接入凭据')"),'direct navigation to node settings');
        await run("document.querySelector('[data-page=team]').click()");
        assert.equal(await run("return new URL(location.href).searchParams.get('page')==='team'"),true);
        await run("window.beforeTeamReload=true");
        await cdp('Page.reload');
        await retry(()=>run("return !window.beforeTeamReload && !$('team').hidden&&$('contextRole').textContent==='服主' && !!document.querySelector('#groupPermissions input[value=\"live.teleport\"]')"),'authorized page restored after reload');
        await run("document.querySelector('[data-team=roles]').click();$('rightsSearch').value='传送';$('rightsSearch').dispatchEvent(new Event('input'))");
        assert.ok(await run("return !$('groupForm').hidden && $('teamMembers').hidden && document.querySelector('#groupPermissions label:not([hidden])')?.textContent.includes('传送')"));
        await capture('team-rights-filter');
        await run("$('rightsSearch').value='';$('rightsSearch').dispatchEvent(new Event('input'))");
        await capture('team-rights');
        await run("document.querySelector('[data-team=members]').click()");
        await run("$('memberEmail').value="+JSON.stringify(staff)+";$('memberGroup').selectedIndex=0;$('memberForm').requestSubmit()");
        await retry(()=>run("return $('memberRows').textContent.includes("+JSON.stringify(staff)+")"),'owner can grant membership from the web');
        await run("$('memberRows').querySelector('button').click()");
        assert.equal(await run("return !$('memberDetails').hidden&&$('memberAccess').textContent.includes('下发警告')"),true);
        await run("document.querySelector('[data-page=operations]').click()");
        await retry(()=>run("return $('operationContent').textContent.includes('编辑阈值规则')"),'owner rules editor');
        await run("Array.from($('operationTabs').children).find(button=>button.textContent==='节点与发布').click()");
        await retry(()=>run("return $('operationContent').textContent.includes('登记主机')&&$('operationContent').textContent.includes('更换接入凭据')"),'owner host and node controls');
        await capture('owner-node-management');
        const v2at=Math.floor(Date.now()/1000);
        const v2name=text=>Buffer.from(text).toString('base64');
        const v2player='P\t32019\t'+randomUUID()+'\t0\t'+v2name('巡查员雨')+'\t'+v2name('重收容区')+'\n';
        await fixture.report(await fixture.policy(),v2player+
            'E\t1\t'+v2at+'\tjoin\t32019\t-\nE\t2\t'+v2at+'\tteam\t32019\t-\t'+v2name('设施')+
            '\nE\t3\t'+v2at+'\trole\t32019\t-\t'+v2name('研究员')+'\n');
        await cdp('Page.navigate',{url:base+'/v2/'});
        await retry(()=>run("return $('roster')?.children.length===3 && $('roster').textContent.includes('研究员')"),'V2 owner sees current team and role');
        assert.equal(await run("return $('roster').textContent.includes('测点员岚')&&$('roster').textContent.includes('入口区')"),true);
        // The fixture is signed in as the owner. The non-override case is covered in qwen-ui.mjs.
        assert.equal(await run("const row=document.querySelector('[data-uid=\"31148\"]');return row.querySelector('.protected')?.textContent.includes('已授权') && !row.querySelector('.actions button').disabled"),true);
        await capture('v2-live');
        await retry(()=>run("return !!document.querySelector('.module-side .nav-tools button')"),'unified module navigation');
        await changeTheme('.module-side','night');
        await capture('live-night');
        await cdp('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
        await changeTheme('.module-side','day');
        assert.ok(await run("return !document.getAnimations().some(a=>a.animationName==='reveal-theme')"));
        await cdp('Emulation.setEmulatedMedia',{features:[]});
        await run("const s=document.querySelector('select[aria-label=阵营]');s.value='设施';s.dispatchEvent(new Event('change'))");
        await retry(()=>run("return $('roster')?.children.length===1&&$('roster').textContent.includes('32019')"),'V2 team filter');
        await run("$('roster').querySelector('.actions button').click()");
        await run("let r=document.querySelector('dialog[open] input[maxlength=\"180\"]');r.value='旧连接操作';r.dispatchEvent(new Event('input'))");
        await fixture.report(await fixture.policy());
        await retry(()=>run("return document.querySelector('dialog .alert')?.textContent.includes('会话已失效')"),'V2 stale target blocked on refresh');
        assert.equal(await run("return document.querySelector('dialog[open] input[maxlength=\"180\"]').value==='旧连接操作'&&document.querySelector('dialog [type=submit]').disabled"),true);
        await capture('v2-left');
        await run("document.querySelector('dialog [autofocus]').click()");
        await retry(()=>run("return !!document.querySelector('.station-choice.discard .choice-go')"),'confirm discarding stale draft');
        await run("document.querySelector('.station-choice.discard .choice-go').click();document.querySelector('.players-live .filters button').click()");
        await run("$('query').value='31147';$('query').dispatchEvent(new Event('input'))");
        await retry(()=>run("return $('roster')?.children.length===1"),'V2 exact UID filter');
        await run("$('roster').querySelector('.actions a').click()");
        await retry(()=>run("return document.querySelector('.archive')?.textContent.includes('UID 31147')"),'V2 player profile');
        await run("document.querySelector('.back').click()");
        await retry(()=>run("return $('query')?.value==='31147'"),'V2 profile preserves filters');
        await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:800,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:800});
        assert.ok(await run("return document.documentElement.scrollWidth<=360"));
        await capture('v2-mobile');
        await run("$('roster').querySelector('.actions button:last-child').click()");
        await retry(()=>run("return document.querySelector('dialog')?.open"),'V2 ban dialog');
        assert.equal(await run("return document.activeElement.textContent==='取消'&&document.querySelector('dialog').textContent.includes('31147')"),true);
        await run("document.activeElement.click()");
        await fixture.report(await fixture.policy(),v2player.replace(/\t[0-9a-f-]{36}\t/,'\t'+randomUUID()+'\t'));
        await run("$('query').value='32019';$('query').dispatchEvent(new Event('input'))");
        await retry(()=>run("return $('roster')?.textContent.includes('32019')"),'V2 new connection reappears');
        await run("$('roster').querySelector('.actions button').click()");
        await retry(()=>run("return !!document.querySelector('dialog[open] #actionDuration input')"),'V2 warning dialog');
        await run("for(const [el,text] of [[$('actionDuration').querySelector('input'),'1h'],[document.querySelector('dialog[open] input[maxlength=\"180\"]'),'同一连接测试']]){el.value=text;el.dispatchEvent(new Event('input'))}");
        await run("document.querySelector('dialog form').requestSubmit()");
        await retry(()=>run("return document.querySelector('.success')?.textContent.includes('警告已登记')"),'V2 warning registered');
        await run("$('roster').querySelector('.actions a').click()");
        await retry(()=>run("return document.querySelector('.archive')?.textContent.includes('同一连接测试')"),'V2 warning in profile');
        await capture('v2-archive');
        assert.ok(await run('return document.documentElement.scrollWidth<=360'));
        await run("document.querySelector('nav a[href=\"#/players\"]').click()");
        await retry(()=>run("return $('directory-search')!=null"),'V2 directory opens independently');
        await run("$('directory-search').value='测点员';$('directory-search').dispatchEvent(new Event('input'))");
        await retry(()=>run("return document.querySelectorAll('.directory [data-player]').length===2"),'V2 nickname search finds unpunished players');
        assert.ok(await run('return document.documentElement.scrollWidth<=360'));
        await capture('v2-directory-mobile');
        await cdp('Emulation.clearDeviceMetricsOverride');
        await capture('v2-directory');
        await run("document.querySelector('[data-player=\"31148\"] .nick').click()");
        await retry(()=>run("return document.querySelector('.archive .facts') && document.querySelector('.archive').textContent.includes('31148')"),'V2 unpunished player profile');
        await capture('v2-clean-profile');
        assert.equal(await run("return !!document.querySelector('.alert.success')"),false,'message from previous UID is cleared');
        const tab=async name=>run("Array.from(document.querySelectorAll('.tabs button')).find(b=>b.textContent==="+JSON.stringify(name)+").click()");
        await tab('游戏动态');
        await retry(()=>run("return document.querySelector('.archive').textContent.includes('测点员岚（UID 31147） 击杀')"),'V2 dual-player event');
        await run("document.querySelector('.archive .log-toggle button').click()");
        await retry(()=>run("return document.querySelector('.archive .log-toggle button').getAttribute('aria-pressed')==='true'&&document.querySelector('.archive').textContent.includes('测点员岚（UID 31147） 击杀')"),'important events in profile');
        await capture('v2-timeline');
        await run("document.querySelector('.back').click()");
        await retry(()=>run("return $('directory-search')?.value==='测点员'&&$('directory-search').offsetWidth>0"),'V2 directory retains filter');
        await run("$('directory-search').value='32019';$('directory-search').dispatchEvent(new Event('input'))");
        await retry(()=>run("return document.querySelector('[data-player=\"32019\"]')!=null"),'V2 search UID');
        await run("document.querySelector('[data-player=\"32019\"] .nick').click()");
        await retry(()=>run("return document.querySelector('.archive')?.textContent.includes('同一连接测试')"),'V2 warning visible after directory search');
        await tab('进出服');
        await retry(()=>run("return document.querySelector('.archive article')?.textContent.includes('设施')"),'V2 visits include first team');
        await tab('管理操作');
        await retry(()=>run("return document.querySelector('.archive article') && document.querySelector('.archive').textContent.includes('下发警告')"),'V2 player-scoped administration history');
        const v2policy=await fixture.policy();
        const v2warn=v2policy.split('\n').find(line=>line.startsWith('C\t')&&line.includes('\twarning\t'));
        assert.ok(v2warn);
        await fixture.report(v2policy,'D\t'+v2warn.split('\t')[1]+'\tinvoked\n');
        await tab('警告');
        await tab('管理操作');
        await retry(()=>run("return document.querySelector('.archive')?.textContent.includes('游戏已调用，效果待确认')"),'V2 shows invocation without claiming success');
        await capture('v2-actions');
        await tab('警告');
        await retry(()=>run("return !!document.querySelector('.archive .revoke')"),'V2 revoke available for this local warning');
        await run("document.querySelector('.archive .revoke').click()");
        await retry(()=>run("return document.querySelector('.archive dialog')?.open&&document.activeElement.textContent==='取消'"),'V2 revoke confirms the exact record and defaults to cancel');
        assert.ok(await run("return document.querySelector('.archive dialog').textContent.includes('32019')"));
        await run("document.querySelector('.archive dialog .red').click()");
        await retry(()=>run("return document.querySelector('.archive article')?.textContent.includes('已撤销') && document.querySelector('.metrics div:nth-child(2) b')?.textContent==='0 条'"),'V2 warning status and count refresh');
        await capture('v2-revoked');
        await run("document.querySelector('nav a[href=\"/v2/audit.html\"]').click()");
        await retry(()=>run("return !!document.querySelector('.audit-line')"),'V2 separate audit page');
        await run("$('audit-player').value='32019';$('audit-player').dispatchEvent(new Event('input'));document.querySelector('.audit-grid').requestSubmit()");
        await retry(()=>run("return document.querySelector('.audit-line')?.textContent.includes('32019')"),'V2 audit filter by UID');
        await capture('v2-audit');
        await run("document.querySelector('.audit-line').click()");
        await retry(()=>run("return document.querySelector('dialog')?.open && document.querySelector('dialog').textContent.includes('操作后')"),'V2 audit snapshots');
        await capture('v2-audit-detail');
        await run("document.querySelector('dialog').close()");
        await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:800,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:800});
        assert.ok(await run("return document.documentElement.scrollWidth<=360"));
        await capture('v2-audit-mobile');
        await cdp('Emulation.clearDeviceMetricsOverride');
        await cdp('Page.navigate',{url:base+'/v2/fleet.html'});
        await retry(()=>run("return !!$('createFleet')"),'owner fleet');
        await run("$('createFleet').click()");
        await run("$('fleetInput').value='误建回收测试';$('fleetInput').dispatchEvent(new Event('input'));$('confirmFleet').click()");
        await retry(()=>run("return $('fleetName')?.textContent==='误建回收测试'&&!!$('installFleet')"),'fleet creation and installer');
        await capture('v2-fleet');
        await run("document.querySelector('.fleet-areas button:nth-child(2)').click();$('changeDeployment').click()");
        await retry(()=>run("return !!$('fleetDeploymentMode')"),'edit deployment');
        await run("const port=document.querySelector('dialog input[aria-describedby=gamePortHint]');port.value='5341';port.dispatchEvent(new Event('input'));$('fleetDeploymentMode').value='mcsm';$('fleetDeploymentMode').dispatchEvent(new Event('change'))");
        await run("$('confirmFleet').click()");
        await retry(()=>run("const detail=document.querySelector('.fdetail')?.textContent;return !document.querySelector('dialog').open&&!!document.querySelector('.fleet-areas')&&detail?.includes('仅插件直连')&&detail.includes('游戏 UDP 端口 5341')"),'persist deployment in control panel');
        await capture('fleet-deployment');
        assert.ok(await run("return !!new URL(location.href).searchParams.get('server') && !!document.querySelector('.fleet-areas')"));
        await run("document.querySelector('.fleet-areas button:last-child').click()");
        assert.ok(await run("return $('removeFleet').offsetWidth>0"));
        await capture('fleet-access');
        async function confirmAction(button){
            await run("$('"+button+"').click()");
            await run("$('confirmFleet').click()");
            await retry(()=>run("return !document.querySelector('dialog').open&&!!document.querySelector('[role=status]')"),button);
        }
        await confirmAction('removeFleet');
        await run("$('fleetBin').click()");
        // Earlier scenarios also left retired servers. Select this fixture before checking restore rights.
        await retry(()=>run("return $('fleetBin').getAttribute('aria-pressed')==='true'&&!!Array.from(document.querySelectorAll('.fitems .fexpand')).find(n=>n.firstChild.textContent.trim()==='误建回收测试')"),'test server in owner bin');
        await run("Array.from(document.querySelectorAll('.fitems .fexpand')).find(n=>n.firstChild.textContent.trim()==='误建回收测试').closest('button').click()");
        await retry(()=>run("return $('fleetName')?.textContent==='误建回收测试'&&!!$('restoreFleet')"),'owner bin');
        await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:800,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:800});
        assert.ok(await run("return document.documentElement.scrollWidth<=360"));
        await capture('v2-fleet-mobile');
        await cdp('Emulation.clearDeviceMetricsOverride');
        await confirmAction('restoreFleet');
        await retry(()=>run("return $('fleetName')?.textContent==='误建回收测试'&&!!$('installFleet')"),'restored');
        await confirmAction('removeFleet');
        console.log('PASS: V2 browser create, install entry, recycle, 360px mobile view, restore and remove.');
        if(process.env.STATION_TEST_OWNER_UPDATE==='1'){
            const createOffer=async (name,mode)=>{
                const serverId=randomUUID()
                const params={method:'POST',headers:{'Content-Type':'application/json','X-Station-Workspace':'1'},
                    body:JSON.stringify({name,serverId,game:'classified'})}
                const created=await cdp('Runtime.evaluate',{expression:"fetch('/workspace/admin/server',"+JSON.stringify(params)+").then(r=>r.json())",returnByValue:true,awaitPromise:true})
                const node=base+'/node/'+serverId+'/', key=created.result.value.nodeToken
                assert.ok(key)
                const headers={'Authorization':'Bearer '+key,'Content-Type':'application/json','X-Station-Process-Owner':mode}
                const post=async(path,body)=>assert.equal((await fetch(node+path,{headers,method:'POST',body:JSON.stringify(body)})).status,204)
                const policy=await fetch(node+'policy',{headers})
                assert.equal(policy.status,200)
                const digest=createHash('sha256').update(await policy.text()).digest('hex').toUpperCase()
                await post('ack',{boot:randomUUID(),digest,telemetry:'station-live-v1\t1\t'+Math.floor(Date.now()/1000)+'\t0\t0.9.5\n'})
                if(mode==='managed'){
                    await post('boot',{at:100})
                    const proc=await (await fetch(node+'process',{headers})).json()
                    await post('process',{revision:proc.revision,status:'stopped'})
                    assert.equal((await fetch(node+'rollout',{headers})).status,204)
                }
                return serverId
            }
            const external=await createOffer('面板直连服','platform')
            const local=await createOffer('独立守护服','managed')
            await cdp('Page.navigate',{url:base+'/workspace.html?login=owner&page=servers'})
            await retry(()=>run("return !!$('offer-"+local+"')?.querySelector('button')"),'owner update entry')
            assert.ok(await run("return !$('offer-"+external+"').querySelector('button') && $('offer-"+external+"').textContent.includes('手动')"))
            await capture('owner-update-list')
            await cdp('Page.navigate',{url:base+'/v2/fleet.html'})
            await retry(()=>run("return document.querySelectorAll('.offerAction').length===1"),'only managed server eligible')
            await run("document.querySelector('.offerAction').previousElementSibling.click()")
            await retry(()=>run("return $('fleetName').textContent==='独立守护服'"),'offer details')
            await capture('owner-update-fleet')
            await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:800,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:800})
            assert.ok(await run("return document.documentElement.scrollWidth<=360"))
            await capture('owner-update-mobile')
            await cdp('Emulation.clearDeviceMetricsOverride')
            await run("document.querySelector('.offerAction').click()")
            await retry(()=>run("return document.querySelector('.station-choice[open]')?.innerText.includes('独立守护服')"),'confirm update target')
            await run("document.querySelector('.station-choice .choice-go').click()")
            await retry(()=>run("return !document.querySelector('.offerAction') && document.body.innerText.includes('等待节点验签')"),'one click submitted')
            console.log('PASS: owner web list and mobile controls, direct plugin hidden, managed click submitted and pending action suppressed.')
        }
        await cdp('Page.navigate',{url:base+'/workspace.html?login=owner&page=servers'});
        await retry(()=>run("return $('serverRows')?.querySelector('button')!=null"),'return to existing workspace').catch(async e=>{
            await capture('workspace-return-failure');
            console.error(await run("return {path:location.pathname,ready:document.readyState,signIn:!!$('accountForm')?.offsetWidth,count:$('serverRows')?.childElementCount}"));
            throw e;
        });
        await fixture.report(await fixture.policy());
        await run("document.querySelector('[data-page=online]').click()");
        await retry(()=>run("return $('onlineRows').textContent.includes('31147')&&$('onlineRows').textContent.includes('入口区')"),'UID roster with location');
        assert.equal(await run("return $('onlineGameState').textContent.includes('阿尔法核弹头')&&$('onlineGameState').textContent.includes('疏散中')"),true);
        assert.equal(await run("return $('capabilityVersion').textContent.includes('0.9.4')&&$('capabilityRows').textContent.includes('待双人验证')"),true);
        assert.equal(await run("return nodeStatus({node_online:true,game_online:true,last_poll:'now',round_state:'unavailable'})==='starting'&&nodeStatus({node_online:false,game_online:true,last_poll:'yesterday',round_state:'unavailable'})==='offline'"),true);
        assert.equal(await run("const round=renderLiveGameState({current:true,plugin_version:'0.9.5',game_state:JSON.stringify({round:'unavailable',power:'unavailable'})});return round==='unavailable'&&$('capabilityVersion').textContent.includes('0.9.5')&&$('capabilityRows').textContent.includes('暂无状态')"),true);
        assert.equal(await run("renderLiveGameState({current:true,plugin_version:'0.9.6',game_state:'{}'});return $('capabilityVersion').textContent.includes('0.9.6')&&$('capabilityRows').textContent.includes('待客户端复测')&&$('capabilityRows').textContent.includes('已验证调用')"),true);
        assert.equal(await run("return /@classified/.test($('onlineRows').textContent)||!$('onlineRows').textContent.includes('测点员岚（UID 31147）')"),false);
        await run("$('onlineRows').querySelector('[data-archive-uid=\"31148\"]').click()");
        await retry(()=>run("return $('onlineArchive').open&&$('archiveTitle').textContent.includes('31148')&&$('archiveScope').textContent.includes('授权逻辑服')"),'protected player has a read-only archive');
        await run("$('archiveView').value='events';$('archiveView').dispatchEvent(new Event('change'))");
        await retry(()=>run("return $('archiveRows').textContent.includes('测点员岚（UID 31147） 击杀 测点员青（UID 31148）')"),'victim archive displays the shared kill');
        await run("window.addEventListener('error',e=>window.closeError=e.message);$('closeArchive').click()");
        await sleep(180);
        if(!await run("return document.activeElement.dataset.archiveUid==='31148'")){
            console.log('Close diagnostic',await run("const b=$('onlineRows').querySelector('[data-archive-uid=\"31148\"]');return [window.closeError,document.activeElement.id,document.activeElement.tagName,$('onlineArchive').open,!!b,b?.offsetWidth,document.hasFocus(),state.active,!!openArchive]"));
            await capture('archive-close-debug');
        }
        await retry(()=>run("return !$('onlineArchive').open&&document.activeElement.dataset.archiveUid==='31148'"),'archive restores focus to its row');
        await run("$('onlineSearch').value='测点员岚';$('onlineSearch').dispatchEvent(new Event('input'))");
        assert.equal(await run("return !$('onlineRows').textContent.includes('31148')&&$('onlineRows').textContent.includes('31147')"),true);
        await run("$('onlineSearch').value='31147';$('onlineSearch').dispatchEvent(new Event('input'))");
        assert.equal(await run("return $('onlineRows').textContent.includes('31148')"),false);
        await run("$('onlineRows').querySelector('[data-archive-uid=\"31147\"]').click()");
        await retry(()=>run("return $('archiveTitle').textContent.includes('31147')&&$('archiveStatus').textContent.includes('没有符合条件')"),'online history lookup uses bare UID');
        await run("$('closeArchive').click()");
        await retry(()=>run("return !$('online').hidden&&$('onlineSearch').value==='31147'&&document.activeElement.dataset.archiveUid==='31147'"),'return to same filtered UID roster');
        await run("Array.from($('onlineRows').querySelectorAll('button')).find(button=>button.textContent==='封禁').click()");
        assert.equal(await run("return $('onlinePenalty').open&&$('onlinePenaltyTarget').textContent.includes('31147')&&$('onlineDuration').querySelector('input').value===''"),true);
        await capture('workspace-player-ban');
        await run("$('cancelOnlinePenalty').click()");
        await retry(()=>run("return !$('onlinePenalty').open&&!$('online').hidden&&$('onlineSearch').value==='31147'"),'cancel stays on the filtered roster');
        await run("Array.from($('onlineRows').querySelectorAll('button')).find(button=>button.textContent==='警告').click();const duration=$('onlineDuration').querySelector('input');duration.value='1h';duration.dispatchEvent(new Event('input'));$('onlinePenaltyReason').value='在线名单入口实测';$('onlinePenaltyForm').requestSubmit()");
        await retry(()=>run("return !$('onlinePenalty').open&&$('status').textContent.includes('处罚已登记')"),'submit warning from player roster');
        const warningFrame=(await fixture.policy()).split('\n').find(line=>line.startsWith('C\t')&&line.includes('\twarning\t'));
        assert.match(Buffer.from(warningFrame.split('\t')[6],'base64').toString(),/在线名单入口实测\nExpires: [^\n]+\nAppeal: QQ 1147/);
        await run("$('onlineRows').querySelector('[data-archive-uid=\"31147\"]').click()");
        await retry(()=>run("return $('archiveRows').textContent.includes('在线名单入口实测')"),'warning was saved to the selected UID');
        await capture('workspace-player-archive');
        await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:800,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:800});
        assert.equal(await run("return $('onlineArchive').getBoundingClientRect().width<=360&&document.documentElement.scrollWidth<=360"),true);
        await capture('workspace-player-archive-mobile');
        await cdp('Emulation.setDeviceMetricsOverride',{width:1320,height:960,deviceScaleFactor:1,mobile:false});
        await run("$('closeArchive').click()");
        await run("document.querySelector('[data-page=playerHistory]').click()");
        await retry(()=>run("return $('historyRows').textContent.includes('31147')"),'directory lists players with punishment history');
        await run("$('historyIdentity').value='测点员岚';$('historyForm').requestSubmit()");
        await retry(()=>run("return $('historyRows').textContent.includes('测点员岚（UID 31147）')"),'directory filters by nickname');
        await run("$('historyIdentity').value='3114';$('historyForm').requestSubmit()");
        await retry(()=>run("return Array.from($('historyRows').querySelectorAll('tbody tr')).map(row=>row.cells[0].textContent).join(',')==='测点员岚（UID 31147）'"),'directory filters on UID prefix');
        await run("$('historyRows').querySelector('button').click()");
        await retry(()=>run("return $('onlineArchive').open&&$('archiveRows').textContent.includes('在线名单入口实测')"),'directory opens the same player archive');
        await run("$('archiveView').value='events';$('archiveView').dispatchEvent(new Event('change'))");
        await retry(()=>run("return $('archiveRows').textContent.includes('测点员岚（UID 31147） 击杀 测点员青（UID 31148）')"),'killer archive displays the shared kill');
        await run("$('closeArchive').click()");
        await retry(()=>run("return !$('playerHistory').hidden&&$('historyIdentity').value==='3114'&&document.activeElement.textContent==='全局档案'"),'directory restores filters and focus');
        await run("document.querySelector('[data-page=gameLogs]').click()");
        await retry(()=>run("return $('gameLogRows').textContent.includes('倒计时中')&&$('gameLogRows').textContent.includes('测点员岚（UID 31147） 击杀 测点员青（UID 31148）')"),'global game log includes state and kill details');
        assert.ok(await run("return !!$('gameLogKind').querySelector('[value=join]')&&!!$('gameLogKind').querySelector('[value=leave]')&&!$('gameLogRows').textContent.includes('进入区域')&&$('gameLogRows').textContent.includes('管理员保护')"));
        await capture('important-events');
        await run("$('gameLogViews').querySelector('[data-mode=all]').click()");
        await retry(()=>run("return $('gameLogRows').textContent.includes('进入区域')&&!!$('gameLogKind').querySelector('[value=join]')"),'complete logs include everyday events');
        await capture('all-events');
        await run("$('gameLogKind').value='join';$('gameLogUid').value='31149';$('gameLogForm').requestSubmit()");
        await retry(()=>run("return !$('gameLogMore').hidden"),'all events has second page');
        await run("$('gameLogKind').value='zone';$('gameLogViews').querySelector('[data-mode=important]').click()");
        await retry(()=>run("return $('gameLogUid').value==='31149'&&$('gameLogKind').value===''&&$('gameLogRows').textContent.includes('加入')&&!$('gameLogMore').hidden"),'view resets cursor and incompatible kind, retains participant');
        await run("$('gameLogMore').click()");
        await retry(()=>run("return $('gameLogRows').textContent.includes('离开')&&$('gameLogMore').hidden"),'important departure across pages');
        await run("$('gameLogUid').value='测点员青';$('gameLogForm').requestSubmit()");
        await retry(()=>run("return $('gameLogRows').textContent.includes('测点员岚（UID 31147） 击杀 测点员青（UID 31148）')&&!$('gameLogRows').textContent.includes('倒计时中')"),'lookup by victim nickname');
        await capture('workspace-nicknames');
        await run("$('gameLogUid').value='31148';$('gameLogKind').value='kill';$('gameLogForm').requestSubmit()");
        await retry(()=>run("return $('gameLogRows').textContent.includes('测点员岚（UID 31147） 击杀 测点员青（UID 31148）')&&!$('gameLogRows').textContent.includes('倒计时中')"),'global game log participant and kind filters');
        await run("Array.from($('gameLogRows').querySelectorAll('button')).find(button=>button.textContent==='测点员岚（UID 31147）').click()");
        await retry(()=>run("return $('onlineArchive').open&&$('archiveView').value==='events'&&$('archiveRows').textContent.includes('测点员岚（UID 31147） 击杀 测点员青（UID 31148）')"),'click killer UID to view its timeline');
        await run("window.addEventListener('error',e=>window.closeError=e.message);$('closeArchive').click()");
        await sleep(180);
        if(!await run("return document.activeElement.textContent==='测点员岚（UID 31147）'")){
            console.log('Timeline diagnostic',await run("return [window.closeError,document.activeElement.id,document.activeElement.tagName,$('onlineArchive').open,document.hasFocus(),state.active,!!openArchive,$('gameLogKind').value]"));
            await capture('timeline-close-debug');
        }
        await retry(()=>run("return !$('gameLogs').hidden&&$('gameLogUid').value==='31148'&&$('gameLogKind').value==='kill'&&document.activeElement.textContent==='测点员岚（UID 31147）'"),'timeline retains filters and focus');
        await run("$('gameLogUid').value='';$('gameLogKind').value='';$('gameLogForm').requestSubmit()");
        await retry(()=>run("return $('gameLogRows').textContent.includes('倒计时中')"),'restore complete timeline');
        await capture('workspace-game-logs');
        // Browsing paginated logs on a slower machine may outlast the 20s live snapshot.
        await fixture.report(await fixture.policy());
        await run("document.querySelector('[data-page=online]').click()");
        await retry(()=>run("return $('onlineRows').textContent.includes('31147')"),'return to roster after game log review');
        await run("$('onlineRows').querySelector('button').click();$('mapTarget').value="+JSON.stringify(fixture.point)+
            ";$('mapTarget').dispatchEvent(new Event('change'))");
        assert.equal(await run("return $('destinationHint').textContent.includes('轻收容区 · SCP-914')&&!$('sendOnline').disabled"),true);
        await capture('workspace-teleport');
        await run("$('onlineAction').requestSubmit()");
        await retry(()=>run("return $('onlineCommands').textContent.includes('轻收容区 · SCP-914')"),'queued map teleport receipt');
        const policy=await fixture.policy();
        const command=policy.split('\n').find(line=>line.startsWith('C\t')&&line.includes('\tteleport_point\t'));
        assert.ok(command?.endsWith('\t'+fixture.point),'selected map point is delivered to the node');
        await fixture.report(policy,'D\t'+command.split('\t')[1]+'\tinvoked\n');
        await run("$('onlineRefresh').click()");
        await retry(()=>run("return $('onlineCommands').textContent.includes('游戏已调用原生操作')"),'game receipt appears in web UI');
        await run("$('onlineCapabilities').open=true");
        assert.equal(await run("return $('capabilityRows').textContent.includes('游戏已调用原生操作')"),true);
        await capture('workspace-capabilities');
        await run("$('onlineCapabilities').open=false");
        await fixture.groupIds();
        await run("document.querySelector('[data-page=titles]').click()");
        await retry(()=>run("return !$('headSave').disabled"),'native title data loaded');
        assert.equal(await run("return !$('headMemberRights').textContent.includes('此 UID 无')&&$('headPresets').children.length>=6"),true);
        await run("$('headPresets').children[1].click()");
        assert.equal(await run("return $('headPreview').dataset.kind==='sample'&&$('headText').value===''&&$('headEnd').value==='#ff8800'"),true);
        await run("for(const char of '合作伙伴'){$('headText').value+=char;$('headText').dispatchEvent(new Event('input'))}");
        assert.equal(await run("return $('headPreview').children.length===4&&$('headPreview').lastChild.style.color==='rgb(255, 136, 0)'"),true);
        await run("$('headFirst').click();$('headColors').querySelector('[title=\"#00FFFF\"]').click();$('headSecond').click();$('headColors').querySelector('[title=\"#FF0088\"]').click()");
        assert.equal(await run("return $('headColor').value==='#00ffff'&&$('headEnd').value==='#ff0088'&&$('headPreview').lastChild.style.color==='rgb(255, 0, 136)'&&$('headColors').querySelector('[aria-pressed=true]').title==='#FF0088'"),true);
        await cdp('Emulation.setDeviceMetricsOverride',{width:967,height:483,deviceScaleFactor:1,mobile:false});
        await run("document.querySelector('.head-grid').scrollIntoView()");
        assert.equal(await run("return document.documentElement.scrollWidth<=967&&$('headFirst').offsetTop===$('headSecond').offsetTop"),true);
        await capture('owner-two-colors');
        await cdp('Emulation.clearDeviceMetricsOverride');
        await run("$('headMix').click();$('headEnd').value='#77ff00';$('headEnd').dispatchEvent(new Event('input'))");
        assert.equal(await run("return $('headPreview').children[1].style.color==='rgb(119, 255, 0)'&&$('headPreview').children[2].style.color==='rgb(0, 255, 255)'"),true);
        await run("$('headText').setSelectionRange(1,3);$('headFirst').click();$('headColors').children[0].click()");
        assert.equal(await run("return $('headPreview').firstChild.style.color==='rgb(0, 255, 255)'&&$('headPreview').children[1].style.color==='rgb(255, 255, 255)'&&$('headPreview').lastChild.style.color==='rgb(119, 255, 0)'"),true);
        await run("$('headText').setSelectionRange(0,0)");
        await run("$('headPresets').children[5].click();$('headSecond').click();$('headColors').children[0].click()");
        assert.equal(await run("return $('headPreview').children[1].style.color==='rgb(255, 255, 255)'&&$('headPreview').children[2].style.color==='rgb(255, 255, 0)'"),true);
        await run("$('headUid').value='31147';$('headUid').dispatchEvent(new Event('change'));$('headText').value='协作';$('headText').dispatchEvent(new Event('input'));$('headPresets').querySelector('button').click()");
        assert.equal(await run("return $('headColors').children.length===147&&$('headPreview').firstChild.style.color==='rgb(51, 255, 255)'&&$('headPreview').lastChild.style.color==='rgb(255, 255, 0)'"),true);
        await capture('workspace-presets');
        await run("$('headForm').requestSubmit()");
        await retry(()=>run("return $('status').textContent.includes('头衔已保存')"),'persist preset');
        assert.equal(await run("return $('headPreview').lastChild.style.color"),'rgb(255, 255, 0)');
        assert.equal(await run("return $('headPresets').children[0].getAttribute('aria-pressed')"),'true');
        await run("$('headSecond').click();$('headColors').querySelector('[title=\"#FF3333\"]').click();$('headForm').requestSubmit()");
        await retry(()=>run("return $('status').textContent.includes('头衔已保存')&&$('headEnd').value==='#ff3333'&&$('headPreview').lastChild.style.color==='rgb(255, 51, 51)'"),'persist second swatch through reload');
        console.log('PASS: presets, typing, both palette slots, range, native picker, save and reload.');
        await run("$('headMode').value='group';$('headMode').dispatchEvent(new Event('change'));$('headGroupName').value='站内测试组';$('headPanelAccess').checked=true;$('headReservedSlot').checked=true;$('headNativeRights').querySelector('input[value=teleport]').checked=true;$('headForm').requestSubmit()");
        await retry(()=>run("return $('status').textContent.includes('身份组已保存')&&$('headGroup').value"),'create game identity group with native rights');
        await capture('workspace-native-identity');
        await run("const group=$('headGroup').value;$('headMode').value='personal';$('headMode').dispatchEvent(new Event('change'));$('headMemberGroup').value=group;$('headMemberGroup').dispatchEvent(new Event('change'));$('headForm').requestSubmit()");
        await retry(()=>run("return $('status').textContent.includes('头衔已保存')&&$('headMemberRights').textContent.includes('传送')&&$('headMemberRights').textContent.includes('预留入服位')"),'native permissions inherited by UID with a personal title');
        await cdp('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:true,screenWidth:390,screenHeight:844});
        assert.equal(await run('return document.documentElement.scrollWidth<=390'),true);
        await capture('workspace-mobile');
        const activePolicy=await fixture.policy();
        await fixture.report(activePolicy);
        await run("$('refreshHeadDelivery').click()");
        await retry(()=>run("return $('headDelivery').textContent.includes('插件已回执')"),'matching identity receipt');
        await run("$('headAccount').scrollIntoView({block:'center'})");
        await capture('v2-binding-mobile');
        await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:720,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:720});
        await run("$('headPreview').scrollIntoView()");
        assert.equal(await run("return document.documentElement.scrollWidth<=360&&$('headColors').getBoundingClientRect().top<720"),true);
        await capture('workspace-palette-mobile');
        await run("$('logout').click()");
        await retry(()=>run("return !$('signIn').hidden&&!$('accountForm').hidden"),'owner logout before center login');
        await run("$('platformEntry').click();$('email').value="+JSON.stringify(first)+";$('password').value="+JSON.stringify(password)+";$('accountForm').requestSubmit()");
        await retry(()=>run("return !$('console').hidden&&state.view?.platform===true&&$('contextRole').textContent===loginNames.platform"),'center login');
        await retry(()=>run("return $('homeActions').textContent.includes('排查节点')"),'platform workbench');
        await capture('platform-home');
        await run("document.querySelector('[data-page=review]').click()");
        await retry(()=>run("return $('proposals').textContent.includes('32148')"),'proposal review queue');
        await run("$('proposals').querySelector('button').click()");
        await retry(()=>run("return !$('proposalCase').hidden&&$('proposalEvents').textContent.includes('UID 32147 击杀 UID 32148 · 轻收容区 · 档案室')&&$('proposalEvidence').naturalWidth>0"),'structured evidence for the victim');
        assert.equal(await run("return $('proposalAudit').textContent.includes('上传截图')&&$('proposalAudit').textContent.includes('提交提案')&&$('proposalHistory').textContent.includes('本服处置')"),true);
        await run("$('proposalArchive').click()");
        await retry(()=>run("return $('onlineArchive').open&&$('archiveRows').textContent.includes('本服处置')"),'reviewer opens player dossier');
        await run("$('closeArchive').click()");
        assert.equal(await run("return document.documentElement.scrollWidth<=390"),true);
        await capture('workspace-proposal-mobile');
        await cdp('Emulation.setDeviceMetricsOverride',{width:1320,height:960,deviceScaleFactor:1,mobile:false});
        await run("$('proposalAuditPanel').open=true;$('proposalCase').scrollIntoView()");
        await capture('workspace-proposal');
        await run("document.querySelector('[data-page=workspaces]').click();$('workspaceQuery').value="+JSON.stringify(first)+";$('workspaceFilters').requestSubmit()");
        await retry(()=>run("return $('workspaceRows').textContent.includes('北区运行组')&&!$('workspaceRows').textContent.includes('南区运行组')"),'center workspace filter');
        await run("$('workspaceRows').querySelector('button').click()");
        await retry(()=>run("return !$('workspaceDetail').hidden&&$('workspaceServers').textContent.includes('机房 A')"),'workspace detail scopes its servers');
        await capture('platform-workspace-directory');
        await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:800,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:800});
        assert.equal(await run('return document.documentElement.scrollWidth<=360'),true);
        await capture('platform-workspace-mobile');
        await cdp('Emulation.setDeviceMetricsOverride',{width:1320,height:960,deviceScaleFactor:1,mobile:false});
        await run("$('workspaceAudit').click()");
        await retry(()=>run("return !$('auditWorkspaceFilter').hidden&&$('auditWorkspaceName').textContent.includes('北区运行组')"),'workspace audit drill-down');
        await run("$('clearAuditWorkspace').click()");
        await retry(()=>run("return $('auditWorkspaceFilter').hidden&&$('auditRows').children.length>0"),'workspace filter cleared');
        await run("$('auditOperation').value='site.settings.update';$('auditFilters').requestSubmit()");
        await retry(()=>run("return $('auditWorkspaceFilter').hidden&&$('auditRows').textContent.includes('调整站点设置')"),'clear workspace audit');
        await run("document.querySelector('[data-page=workspaces]').click()");
        await retry(()=>run("return !$('workspaceDetail').hidden&&$('workspaceDetailName').textContent==='北区运行组'"),'workspace detail restored');
        await run("$('workspaceAccount').click()");
        await retry(()=>run("return $('accountRows').textContent.includes("+JSON.stringify(first)+")"),'workspace account drill-down');
        await run("document.querySelector('[data-page=platform]').click()");
        await retry(()=>run("return $('platformRows').textContent.includes('机房 A')"),'live diagnostics table');
        await run("$('platformRows').querySelector('button').click()");
        assert.equal(await run("return !$('platformDetail').hidden&&$('platformDiagnostics').textContent.includes('最近插件心跳')"),true);
        await run("document.querySelector('[data-page=siteAudit]').click()");
        await retry(()=>run("return !$('siteAudit').hidden"),'site audit visible');
        await run("$('auditOperation').value='site.settings.update';$('auditFilters').requestSubmit()");
        await retry(()=>run("return $('auditRows').textContent.includes('调整站点设置')"),'automatic site audit records');
        await run("document.querySelector('[data-page=alerts]').click()");
        const incidentRow="Array.from($('alertRows').querySelectorAll('tbody tr')).find(row=>row.textContent.includes('重启频率过高'))";
        await retry(()=>run("return !!("+incidentRow+")"),'site alert desk');
        await capture('platform-alerts');
        await run("("+incidentRow+").querySelectorAll('button')[1].click()");
        await retry(()=>run("return !("+incidentRow+")"),'confirmed incident leaves pending list');
        await run("$('alertState').value='seen';$('alertState').dispatchEvent(new Event('change'))");
        await retry(()=>run("return ("+incidentRow+")?.textContent.includes('已确认')"),'confirmed incident is visible');
        await cdp('Emulation.setDeviceMetricsOverride',{width:360,height:800,deviceScaleFactor:1,mobile:true,screenWidth:360,screenHeight:800});
        assert.equal(await run('return document.documentElement.scrollWidth<=360'),true);
        await capture('platform-alerts-mobile');
        await cdp('Emulation.setDeviceMetricsOverride',{width:1320,height:960,deviceScaleFactor:1,mobile:false});
        await run("("+incidentRow+").querySelectorAll('button')[1].click()");
        await retry(()=>run("return !("+incidentRow+")"),'reopened incident leaves confirmed list');
        await run("document.querySelector('[data-page=accounts]').click();$('accountSearch').value="+JSON.stringify(second)+";$('accountFilters').requestSubmit()");
        await retry(()=>run("return $('accountRows').textContent.includes("+JSON.stringify(second)+")"),'platform account search');
        await run("$('accountRows').querySelector('.reset-shortcut').click()");
        assert.ok(await run("return $('accountDrawer').open && !$('accountResetFields').hidden && $('accountAction').value==='password-reset'"));
        await capture('account-reset');
        await run("$('accountResetPassword').value='fixture';$('dismissDrawer').click()");
        assert.ok(await run("return !$('accountDrawer').open && !$('accountResetPassword').value"));
        await run("$('accountRows').querySelector('button').click()");
        assert.equal(await run("return !$('accountControl').hidden&&Array.from($('accountAction').options).some(row=>row.value==='disable')"),true);
        await run("$('accountAction').value='password-reset';$('accountAction').dispatchEvent(new Event('change'))");
        assert.equal(await run("return !$('accountResetFields').hidden&&$('accountResetPassword').required"),true);
        await run("$('accountAction').value='rename';$('accountAction').dispatchEvent(new Event('change'))");
        const viewport=await cdp('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:true,screenWidth:390,screenHeight:844});
        assert.equal(await run('return document.documentElement.scrollWidth<=390'),true);
        await cdp('Emulation.clearDeviceMetricsOverride');
        await capture('platform-accounts');
        await run("document.querySelector('[data-page=siteSettings]').click()");
        await retry(()=>run("return $('settingSiteName').value==='站点 1147'"),'platform site settings load');
        for(const tab of ['access','checks','governance','operations','general']){
            assert.equal(await run(`document.querySelector('[data-site-tab=${tab}]').click();return ${tab==='governance'?"!$('governanceForm').hidden":`!document.querySelector('[data-site-panel=${tab}]').hidden`}`),true);
        }
        await capture('platform-site-settings');
        await run("$('settingSiteName').value='测试草稿';$('settingSiteName').dispatchEvent(new Event('input',{bubbles:true}))");
        assert.ok(await run("return $('policyDirty').textContent.includes('1 项') && !$('undoPolicy').disabled"));
        await run("$('undoPolicy').click()");
        assert.ok(await run("return $('settingSiteName').value==='站点 1147' && $('undoPolicy').disabled"));
        await run("document.querySelector('[data-site-tab=checks]').click();$('checkMail').click()");
        await retry(()=>run("return /连接|认证/.test($('status').textContent)"),'SMTP check UI and endpoint');
        await cdp('Page.navigate',{url:base+'/v2/fleet.html'});
        await retry(()=>run("return !!$('newOpsTeam')"),'central operations');
        if(process.env.STATION_TEST_SIGNED==='1'){
            assert.ok(await run("return !!$('pluginMinimum') && $('forceAll').disabled && !!$('pluginStatus')"))
            console.log('PASS: platform plugin minimum, global and individual update controls visible.')
        }
        await capture('v2-fleet-center');
        await run("$('newOpsTeam').click()");
        await retry(()=>run("return document.querySelector('dialog')?.open && document.querySelectorAll('dialog input[type=checkbox]').length>0"),'team server choices');
        await capture('v2-fleet-team');
    } finally {
        if(browser&&socket?.readyState===WebSocket.OPEN){
            socket.send(JSON.stringify({id:999999,method:'Browser.close'}));
            await sleep(350);
        }
        socket?.close();
        desktop.kill();
    }
}
try {
    for(let i=0;i<45;i++){
        try{if((await fetch(base+'/workspace.html')).ok)break;}catch{}
        if(i===44)throw Error('Workspace HTTPS did not become ready');
        await sleep(250);
    }
    for(const [where,marker] of [['/','/home.js'],['/index.html','/network.svg'],['/?scope=platform','/console-ui.js'],['/workspace.html','id="publicAppeal"'],['/appeal.html','id="appealLanguage"']]){
        const response=await fetch(base+where,{redirect:'manual'});
        assert.equal(response.status,200,where);
        assert.ok((await response.text()).includes(marker),where);
    }
    console.log('PASS: anonymous home, legacy scoped console, sign-in and multilingual appeal guide.');
    if(process.env.STATION_TEST_PILOT==='1'){
        await signup(owner,first,password);await create(owner,'更新验证');
        await signup(other,second,password);await create(other,'中心验证');
        execFileSync(dotnet,[dll,'workspace-admin',second],{windowsHide:true});
        await expect(other,'/workspace/login',{email:second,password,role:'platform'},200);
        const fleet='/workspace/admin/v2/fleet';
        const inventory=()=>expect(other,fleet,undefined,200);
        const {actor,plugin}=await inventory();
        assert.ok(plugin.digest&&plugin.latest);
        async function addServer(name){
            const serverId=randomUUID();
            const {nodeToken}=await expect(owner,'/workspace/admin/server',{serverId,name,game:'classified'},201);
            const node=base+'/node/'+serverId+'/';
            const headers={'Authorization':'Bearer '+nodeToken,'Content-Type':'application/json','X-Station-Process-Owner':'managed'};
            let tick=0,boot=randomUUID();
            async function report(version,restart=false){
                if(restart)boot=randomUUID();
                const policy=await fetch(node+'policy',{headers});
                assert.equal(policy.status,200);
                const digest=createHash('sha256').update(await policy.text()).digest('hex').toUpperCase();
                const telemetry='station-live-v1\t'+(++tick)+'\t'+Math.floor(Date.now()/1000)+'\t0\t'+version+'\nS\tround\twaiting\n';
                assert.equal((await fetch(node+'ack',{method:'POST',headers,body:JSON.stringify({boot,digest,telemetry})})).status,204);
            }
            await report('0.9.5');
            return {serverId,report};
        }
        const sample=await addServer('单台试用'),next=await addServer('等待扩批');
        const push=async (action,body,status)=>expect(other,fleet+'/plugin-policy',
            {action,actor,digest:plugin.digest,revision:(await inventory()).plugin.revision,...body},status);
        const pilot={pilot:sample.serverId};
        await push('all',pilot,409);
        await push('single',{server:sample.serverId},200);
        await sample.report(plugin.latest);
        assert.equal((await inventory()).pilot.plugin,null);
        await push('all',pilot,409);
        await sample.report(plugin.latest,true);
        assert.equal((await inventory()).pilot.plugin,sample.serverId);
        await push('all',{pilot:next.serverId},409);
        await sample.report('0.9.5',true);
        await push('all',pilot,409);
        await sample.report(plugin.latest,true);
        await push('all',pilot,200);
        assert.equal((await inventory()).rows.find(s=>s.id===next.serverId).plugin_target,plugin.latest);
        console.log('PASS: single pilot, prior boot, changed target, rollback, explicit verified expansion.');
    }else if(process.env.STATION_TEST_QWEN==='1'){
        await signup(owner,first,password);
        await create(owner,'翻译测试');
        await signup(other,second,password);
        execFileSync(dotnet,[dll,'workspace-admin',second],{windowsHide:true});
        await expect(other,'/workspace/login',{email:second,password,role:'platform'},200);
        await (await import('./qwen.mjs')).verify({owner,admin:other,anonymous:client(),expect});
    }else if(process.env.STATION_TEST_PANEL){
        await signup(owner,first,password);await signup(other,second,password)
        await create(owner,'测试主机');await create(other,'隔离主机')
        await (await import('./desk.mjs')).verifyDesk({base,owner,other,expect})
        if(process.env.STATION_TEST_POLICY){
            await new Promise((resolve,reject)=>spawn(dotnet,[dll,'workspace-admin',second],{stdio:'inherit'}).on('exit',code=>code===0?resolve():reject(Error('Administrator promotion failed'))))
            await expect(other,'/workspace/login',{email:second,password,role:'platform'},200)
            const foreign=client()
            await signup(foreign,'another-'+nonce+'@example.test',password)
            await create(foreign,'独立空间')
            await (await import('./plugin-policy.mjs')).verifyPolicy({base,owner,admin:other,foreign,expect})
        }
    }else if(process.env.STATION_TEST_ADMIN_RECOVERY==='1'){await checkAdminRecovery();}
    else if(process.env.STATION_TEST_MFA==='1'){await checkMfa();}
    else if(process.env.Workspace__Cap__Secret){await checkCaptcha();if(exe)await browserCheck(null,true);}
    else{
    await expect(intruder,'/workspace/admin/overview',undefined,403,{omitHeader:true});
    await expect(intruder,'/workspace/admin/overview',undefined,401);
    await signup(owner,first,password);
    await signup(other,second,password);
    const a=await create(owner,'北区运行组');
    const b=await create(other,'南区运行组');
    assert.notEqual(a.code,b.code);
    assert.equal((await fetch(base+'/player.html')).status,404);
    assert.equal((await fetch(base+'/api/player/profile')).status,404);
    if(process.env.STATION_VERIFY_DOWNLOADS==='1'){
        const landing=await fetch(base+'/downloads/');
        assert.match(landing.headers.get('Cache-Control')||'',/no-store/);
        const page=await landing.text();
        for(const entry of ['/workspace.html','/v2/','/v2/fleet.html','/v2/audit.html','/downloads/?v=610']){
            const current=await fetch(base+entry);
            assert.equal(current.status,200);
            assert.match(current.headers.get('Cache-Control')||'',/no-store/);
        }
        for(const suffix of ['Windows.exe','Android.apk']){
            const name='Station-1147-'+'D.6.8.0'+'-'+suffix;
            const legacy=await fetch(base+'/downloads/Station-1147-D.5.13-'+suffix,{method:'HEAD',redirect:'manual'});
            assert.equal(legacy.status,302);
            assert.equal(legacy.headers.get('Location'),'/downloads/'+name);
            assert.ok(page.includes('/downloads/'+name));
            const file=await fetch(base+'/downloads/'+name);
            assert.equal(file.status,200);
            assert.ok(file.headers.get('Content-Disposition').includes('attachment'));
            const bytes=Buffer.from(await file.arrayBuffer());
            assert.deepEqual(bytes,await readFile(join(dirname(dll),'client-files',name)));
            const meta=await (await fetch(base+'/downloads/client-update/'+suffix.split('.')[0].toLowerCase())).json();
            assert.equal(meta.sha256,createHash('sha256').update(bytes).digest('hex'));
            assert.equal(meta.url,'/downloads/'+name);
            assert.equal(meta.size,bytes.length);
            const partial=await fetch(base+'/downloads/'+name,{headers:{Range:'bytes=0-15'}});
            assert.equal(partial.status,206);
            assert.deepEqual(Buffer.from(await partial.arrayBuffer()),bytes.subarray(0,16));
        }
        assert.equal((await fetch(base+'/downloads/Station.Node.exe')).status,404);
        console.log('PASS: both client downloads, checksums, range requests and node file isolation.');
    }
    const serverId=randomUUID();
    const enrollment=await expect(owner,'/workspace/admin/server',{serverId,name:'机房 A',game:'classified'},201);
    {
        const route='/workspace/admin/native/'+serverId, upload='/node/'+serverId+'/native-inventory';
        const agent=client();
        const post=async inventory=>{
            const data=JSON.stringify(inventory);
            const stamp=createHash('sha256').update(data).digest('hex').toUpperCase();
            await expect(agent,upload,{stamp,data},200,{bearer:enrollment.nodeToken});
            return stamp;
        };
        const preview=()=>expect(owner,route,undefined,200);
        const apply=(v,opts={},status=200)=>expect(owner,route,{stamp:v.scan.stamp,version:v.scan.version,check:v.check,action:'import',mode:'once',...opts},status);
        await expect(other,route,undefined,403);
        await expect(other,route,{action:'import'},403);
        await expect(agent,upload,{stamp:'0'.repeat(64)},401,{bearer:randomUUID()});
        assert.equal((await preview()).ready,false);
        const g={number:93001,tag:'<color=#33FFFF>管理</color>',panel:true,reservedSlot:true,invalid:false,rights:['bankick'],uids:['701','702']};
        const src={groups:[g,{...g,number:93002,uids:['701']},{...g,number:93003,panel:false,reservedSlot:false,rights:[],uids:['703']}],
            bans:[{uid:'704',until:'140000000000000000',reason:'测试'},{uid:'705',until:'131000000000000000',reason:'历史'}],issues:[],issueCount:0};
        await post(src);
        const first=await preview();
        assert.deepEqual(first.plan.convertible,[93003]);
        assert.deepEqual(first.plan.candidates['701'],[93001,93002]);
        await apply(first,{personal:[93001]},409);
        const result=await apply(first,{personal:[93003],choices:{701:93002},mode:'watch'});
        assert.deepEqual(result,{groups:3,members:3,bans:2,mode:'watch'});
        await apply(first,{},409);
        const again=await preview();
        assert.equal(again.plan.bans.length+again.plan.groups.length+Object.keys(again.plan.candidates).length,0);
        const policy=async()=>(await fetch(base+'/node/'+serverId+'/policy',{headers:{Authorization:'Bearer '+enrollment.nodeToken}})).text();
        const rules=await policy();
        const encodedUid=uid=>Buffer.from(uid+'@classified').toString('base64');
        assert.ok(rules.includes(encodedUid(704))&&!rules.includes(encodedUid(705)));
        const identity=Buffer.from(rules.split('\n').find(r=>r.startsWith('Q\tstation-identity-v2')).split('\t')[3],'base64').toString();
        assert.ok(identity.includes('702\tbankick\t')&&identity.includes('703\t\t'));
        g.uids.push('706');
        await post(src);
        const auto=await preview();
        assert.ok(auto.history[0].automatic&&auto.history[0].members===1);
        await apply(auto,{action:'rollback',batch:again.history[0].id},409);
        await apply(auto,{action:'rollback',batch:auto.history[0].id});
        await apply(await preview(),{action:'rollback',batch:again.history[0].id});
        assert.ok(!(await policy()).includes(encodedUid(704)));
        if(process.env.STATION_NATIVE_SAMPLE){
            const {copyFile,rm,readdir}=await import('node:fs/promises');
            const dir=await mkdtemp(join(tmpdir(),'station-migrate-'));
            const handler=http.createServer((req,res)=>{
                if(!req.url.endsWith('/native-inventory')){res.writeHead(404);res.end();return;}
                let body='';req.setEncoding('utf8');req.on('data',chunk=>body+=chunk);
                req.on('end',()=>{const msg=JSON.parse(body);if(msg.data)handler.received=msg;res.end(msg.data?'ok':'send');});
            });
            await new Promise(done=>handler.listen(0,'127.0.0.1',done));
            let child;
            try{
                for(const name of ['admins.ini','bans.ini'])await copyFile(join(process.env.STATION_NATIVE_SAMPLE,name),join(dir,name));
                for(const sub of ['Plugins','SCP Classified Site_Data'])await mkdir(join(dir,sub));
                await writeFile(join(dir,'SCP Classified Site.exe'),'fixture');
                const sid=execFileSync('whoami.exe',['/user','/fo','csv','/nh'],{windowsHide:true}).toString().match(/S-1-[0-9-]+/)[0];
                child=spawn(process.env.STATION_TEST_NODE,[],{windowsHide:true,stdio:'ignore',env:{...process.env,STATION_SERVER_ID:serverId,
                    STATION_CENTER:'http://127.0.0.1:'+handler.address().port,STATION_GAME_SID:sid,STATION_CLASSIFIED_ROOT:dir,
                    STATION_CACHE_DIR:dir,STATION_NODE_TOKEN:randomUUID(),STATION_GAME_EXE:''}});
                for(let attempt=0;attempt<120&&!handler.received;attempt++)await sleep(100);
                assert.ok(handler.received,'node scan');
                const data=handler.received.data;
                assert.ok(!/password|"(ip|did|hwid)"\s*:/i.test(data));
                assert.ok((await readdir(join(dir,serverId.replaceAll('-',''),'native-backups'))).some(x=>x.endsWith('.dpapi')));
                await expect(agent,upload,handler.received,200,{bearer:enrollment.nodeToken});
                const sample=await preview();
                const summary=await apply(sample);
                console.log('PASS sample:',summary,'conflicts',Object.values(sample.plan.candidates).filter(v=>v.length>1).length,'issues',sample.plan.issues.length);
                assert.ok(summary.groups>0&&summary.members>0&&summary.bans===3);
                const done=await preview();
                assert.equal(done.plan.bans.length+done.plan.groups.length,0);
                await apply(done,{action:'rollback',batch:done.history[0].id});
                for(const name of ['admins.ini','bans.ini'])assert.ok((await readFile(join(dir,name))).equals(await readFile(join(process.env.STATION_NATIVE_SAMPLE,name))));
            }finally{
                if(child&&child.exitCode===null){const exit=new Promise(done=>child.once('exit',done));child.kill();await exit;}
                handler.close();handler.closeAllConnections();
                await rm(dir,{recursive:true,force:true,maxRetries:3});
            }
            await post(src);
        }
        console.log('PASS: native migration, isolated roles, stale preview, watch, policy and rollback.');
    }
    await expect(other,'/workspace/admin/package',{serverId,nodeToken:enrollment.nodeToken},403);
    await expect(other,'/workspace/admin/package',{serverId,filesOnly:true},403);
    const files=Buffer.from(await expect(owner,'/workspace/admin/package',{serverId,filesOnly:true},200));
    if(process.env.STATION_UPDATE_BUNDLE){
        assert.ok(files.equals(await readFile(process.env.STATION_UPDATE_BUNDLE)));
        assert.ok(files.includes('Export-NativeBackup.ps1'));
        console.log('PASS: owner-only release is identical to the verified update ZIP.');
    }
    assert.ok(files.includes('Plugins/Station.Game.Classified.dll')&&files.includes('Station.Node.exe')&&!files.includes('secrets/')&&!files.includes('server.json'));
    const rev=(await expect(owner,'/workspace/admin/nodes/'+serverId+'/credential',undefined,200)).revision;
    await expect(other,'/workspace/admin/package',{serverId,reissue:true,revision:rev},403);
    await expect(owner,'/workspace/admin/package',{serverId,reissue:true,revision:rev,instance:{gameRoot:'../invalid',gamePort:8888,mode:'platform'}},400);
    await expect(owner,'/workspace/admin/package',{serverId,reissue:true,revision:rev+1},409);
    const zip=await expect(owner,'/workspace/admin/package',{serverId,nodeToken:enrollment.nodeToken},200);
    const archive=Buffer.from(zip);
    assert.equal(archive.subarray(0,2).toString(),'PK');
    for(const name of ['Station.Node.exe','Plugins/Station.Game.Classified.dll','Station/server.json','Station/secrets/server.token','Station/host.json'])
        assert.ok(archive.includes(name),name);
    if(process.platform==='win32'){
        const folder=await mkdtemp(join(tmpdir(),'station-node-profile-'));
        const gameRoot=join(folder,'实际游戏服');
        for(const sub of ['Plugins','SCP Classified Site_Data'])await mkdir(join(gameRoot,sub),{recursive:true});
        await writeFile(join(gameRoot,'SCP Classified Site.exe'),'validation fixture');
        const route='/workspace/admin/package', payload={serverId,nodeToken:enrollment.nodeToken};
        await expect(owner,route,{...payload,instance:{gameRoot:'../invalid',gamePort:8888,mode:'platform'}},400);
        await expect(owner,route,{...payload,instance:{gameRoot,gamePort:65536,mode:'platform'}},400);
        const zipFile=join(folder,'node.zip');
        const manifest=join(folder,'host.json');
        await writeFile(manifest,'["实际游戏服/Station/server.json"]');
        const panel=Buffer.from(await expect(owner,route,{...payload,instance:{gamePort:9901,mode:'mcsm'}},200));
        assert.ok(panel.includes('Station/direct.txt')&&panel.includes('Plugins/Station.Game.Classified.dll')&&!panel.includes('Station.Node.exe'));
        console.log('PASS: fixed-start MCSM archive contains direct plugin credentials without a node executable.');
        for(const mode of ['platform','managed']){
            const configured=await expect(owner,route,{...payload,instance:{gameRoot,gamePort:9901,mode}},200);
            await writeFile(zipFile,Buffer.from(configured));
            execFileSync('tar.exe',['-xf',zipFile,'-C',gameRoot],{windowsHide:true});
            if(process.env.Workspace__DeploymentDirectory){
                const dll='Station.Game.Classified.dll';
                assert.deepEqual(await readFile(join(gameRoot,'Plugins',dll)),await readFile(join(process.env.Workspace__DeploymentDirectory,dll)));
            }
            const profile=JSON.parse(await readFile(join(gameRoot,'Station','server.json'),'utf8'));
            if(process.env.STATION_TEST_SIGNED==='1'){
                assert.equal(profile.ReleasePublicCert,mode==='managed'?'release.cer':null)
                if(mode==='managed')assert.deepEqual(await readFile(join(gameRoot,'Station','release.cer')),await readFile(join(process.env.Workspace__DeploymentDirectory,'release.cer')))
            }
            assert.equal(profile.GameRoot,'..');
            assert.equal(profile.EnableGameDnsFallback,mode==='managed');
            assert.equal(profile.GameArguments,mode==='platform'?null:'-batchmode -nographics');
            assert.match(execFileSync(join(gameRoot,'Station','Station.Node.exe'),['check-host',manifest],{encoding:'utf8',windowsHide:true}),new RegExp(mode+' UDP 9901'));
        }
        console.log('PASS: generated Windows node package passes its own deployment validator.');
    }
    assert.equal((await fetch(base+'/node/'+serverId+'/policy',{headers:{Authorization:'Bearer '+enrollment.nodeToken}})).status,200);
    await expect(other,'/workspace/admin/group',{action:'create',name:'Invalid',servers:[serverId],permissions:['audit']},403);
    const {id}=await group(owner,undefined,serverId,['audit']);
    await expect(intruder,'/workspace/send-code',{role:'member',entry:a.code,email:staff},403);
    await expect(owner,'/workspace/admin/member',{action:'assign',email:staff,group:id},200);
    await signup(member,staff,password,'member');
    if(process.env.STATION_TEST_MARKET==='1'){
        const {testMarket}=await import('./market.mjs');
        await testMarket({base,owner,other,member,groupId:id,serverId,expect,nodeToken:enrollment.nodeToken});
        const {testDeveloper}=await import('./developer.mjs');
        const admin=client(),email='reviewer-market-'+nonce+'@example.test';
        await signup(admin,email,password);
        execFileSync(dotnet,[dll,'workspace-admin',email],{windowsHide:true});
        await expect(admin,'/workspace/login',{email,password,role:'platform'},200);
        await testDeveloper({base,owner,other,member,admin,server:serverId,group:id,expect});
    }
    await expect(intruder,'/workspace/login',{email:staff,password,role:'member',entry:b.code},403);
    const wrongRole=await expect(intruder,'/workspace/login',{email:staff,password,role:'owner'},403);
    assert.deepEqual(wrongRole.roles,['member']);
    const secondServer=randomUUID();
    const otherEnrollment=await expect(other,'/workspace/admin/server',{serverId:secondServer,name:'机房 B',game:'scpsl',reason:'隔离测试'},201);
    const secondGroup=await group(other,undefined,secondServer,['warnings']);
    await expect(other,'/workspace/admin/member',{action:'assign',email:staff,group:secondGroup.id},200);
    await expect(intruder,'/workspace/login',{email:staff,password,role:'member',entry:b.code},200);
    const neutral=client();
    await expect(neutral,'/workspace/login',{email:staff,password,role:'member'},200);
    let neutralState=await expect(neutral,'/workspace/admin/overview',undefined,200);
    assert.equal(neutralState.workspace,null);
    assert.equal(neutralState.choices.length,2);
    await expect(neutral,'/workspace/admin/context',{context:a.id},200);
    neutralState=await expect(neutral,'/workspace/admin/overview',undefined,200);
    assert.equal(neutralState.workspace.id,a.id);
    await expect(member,'/api/servers/'+serverId+'/audit',undefined,200);
    await expect(member,'/workspace/admin/audit?server='+serverId,undefined,200);
    const alertList=who=>expect(who,'/workspace/admin/alerts',undefined,200);
    const alertAction=(who,row,action,status)=>expect(who,'/workspace/admin/alerts/'+row.alert_key+'/acknowledgment',
        {action,occurrence:row.occurrence},status);
    const memberAlerts=await alertList(member);
    const auditContext='/workspace/admin/v2/audit-context';
    const auditMember=await expect(member,auditContext,undefined,200);
    assert.deepEqual(auditMember.servers.map(s=>s.id),[serverId]);
    assert.ok(auditMember.permissions.includes('audit.read'));
    const exportPath='/workspace/admin/audit/export?server=';
    const exportFile=await member(exportPath+serverId);
    assert.equal(exportFile.status,200);
    assert.ok(exportFile.body.rows.every(row=>row.server_id===serverId));
    await expect(member,exportPath+secondServer,undefined,403);
    const pluginAlert=memberAlerts.find(row=>row.server_id===serverId&&row.code==='game_stale');
    assert.ok(pluginAlert);
    assert.ok(memberAlerts.every(row=>row.server_id===serverId));
    assert.ok(!(await alertList(other)).some(row=>row.server_id===serverId));
    await alertAction(member,pluginAlert,'acknowledge',403);
    await alertAction(other,pluginAlert,'acknowledge',409);
    await alertAction(owner,pluginAlert,'acknowledge',204);
    await alertAction(owner,pluginAlert,'acknowledge',204);
    assert.ok((await alertList(member)).find(row=>row.alert_key===pluginAlert.alert_key).acknowledged_at);
    await alertAction(owner,pluginAlert,'reopen',204);
    assert.equal((await alertList(member)).find(row=>row.alert_key===pluginAlert.alert_key).acknowledged_at,null);
    const alertAudit=await expect(owner,'/workspace/admin/audit?kind=alert.acknowledge',undefined,200);
    assert.equal(alertAudit.rows.length,1);
    await expect(member,'/workspace/admin/audit',undefined,403);
    await expect(member,'/api/servers/'+serverId+'/penalties',undefined,403);
    await expect(member,'/api/servers/'+secondServer+'/warnings',undefined,403);
    await expect(intruder,'/api/servers/'+secondServer+'/warnings',undefined,200);
    await expect(intruder,'/api/servers/'+serverId+'/audit',undefined,403);
    await group(owner,id,serverId,['warning.issue','warning.revoke','template.edit']);
    assert.deepEqual(await alertList(member),[]);
    await expect(member,'/api/servers/'+serverId+'/audit',undefined,403);
    await expect(member,'/workspace/admin/audit?server='+serverId,undefined,403);
    const nodeRoute='/api/servers/'+serverId+'/';
    const warn={requestId:randomUUID(),kind:'warning',player:'1147',original:'隔离测试'};
    const warning=await expect(member,nodeRoute+'penalties',warn,200);
    const sameWarning=await expect(member,nodeRoute+'penalties',{...warn,player:'1147@classified'},200);
    assert.equal(sameWarning.id,warning.id);
    await expect(member,nodeRoute+'penalties',{...warn,player:'测点员岚',requestId:randomUUID()},400);
    await expect(member,nodeRoute+'penalties',{...warn,kind:'ban',requestId:randomUUID()},403);
    const ban=await expect(owner,nodeRoute+'penalties',{...warn,kind:'ban',requestId:randomUUID()},200);
    await expect(member,nodeRoute+'revoke',{penaltyId:ban.id},403);
    await expect(member,nodeRoute+'revoke',{penaltyId:warning.id},200);
    await expect(member,nodeRoute+'templates',{action:'create',kind:'both',tag:'测试',body:'预设文本'},200);
    await expect(member,nodeRoute+'rules',{action:'create',disposition:'kick',threshold:3},403);
    const rename='/workspace/admin/server/'+serverId+'/name';
    await expect(member,rename,{name:'越权改名',previousName:'机房 A'},403);
    await expect(other,rename,{name:'跨服主改名',previousName:'机房 A'},403);
    await expect(owner,rename,{name:'机房 A 改名',previousName:'机房 A'},200);
    await expect(owner,rename,{name:'版本过期',previousName:'机房 A'},409);
    const memberDirectory=await expect(member,'/workspace/admin/overview',undefined,200);
    assert.equal(memberDirectory.servers.find(server=>server.id===serverId).name,'机房 A 改名');
    await expect(owner,rename,{name:'机房 A',previousName:'机房 A 改名'},200);
    const renameAudit=await expect(owner,'/workspace/admin/audit?kind=workspace.server.rename&player='+serverId,undefined,200);
    assert.equal(renameAudit.rows.length,2);
    const local=await expect(owner,nodeRoute+'player-history?player=1147%40classified',undefined,200);
    assert.equal(local.length,2);
    assert.ok(local.some(row=>row.id===warning.id&&row.revoked));
    assert.deepEqual(await expect(owner,nodeRoute+'player-history?player=1147',undefined,200),local);
    await expect(owner,nodeRoute+'player-history?player='+encodeURIComponent('测点员岚'),undefined,400);
    const uidAudit=await expect(owner,'/workspace/admin/audit?kind=ban.create&player=1147',undefined,200);
    assert.ok(uidAudit.rows.some(row=>row.target==='1147@classified'));
    const archiveRoute='/workspace/admin/player-archive?server='+serverId+'&player=1147';
    const directoryRoute='/workspace/admin/player-directory?server='+serverId;
    await expect(client(),archiveRoute,undefined,401);
    await expect(other,archiveRoute,undefined,403);
    await expect(member,archiveRoute,undefined,403);
    await expect(client(),directoryRoute,undefined,401);
    await expect(other,directoryRoute,undefined,403);
    await expect(member,directoryRoute,undefined,403);
    await group(owner,id,serverId,['penalty.read']);
    const visibleArchive=await expect(member,archiveRoute+'&kind=warning',undefined,200);
    assert.equal(visibleArchive.scope,'workspace');
    assert.deepEqual(visibleArchive.rows.map(row=>row.id),[warning.id]);
    const playerDirectory=await expect(member,directoryRoute+'&q=114',undefined,200);
    assert.equal(playerDirectory.rows.length,1);
    assert.equal(playerDirectory.rows[0].player,'1147@classified');
    assert.equal(playerDirectory.rows[0].warnings,1);
    const rosterRoute='/workspace/admin/v2/live';
    await expect(client(),rosterRoute,undefined,401);
    await expect(member,rosterRoute,undefined,403);
    await group(owner,id,serverId,['live.read']);
    const scoped=await expect(member,rosterRoute,undefined,200);
    await expect(member,auditContext,undefined,403);
    for(let denied=0;denied<5;denied++)await expect(member,'/workspace/admin/audit?server='+serverId,undefined,403);
    const deniedAudit=await expect(owner,'/workspace/admin/audit?kind=access.denied&server='+serverId,undefined,200);
    assert.ok(deniedAudit.rows.length>=5);
    const incident=(await alertList(owner)).find(item=>item.code==='access_denied'&&item.server_id===serverId);
    assert.ok(incident?.occurrences>=5);
    assert.ok(!(await alertList(other)).some(item=>item.alert_key===incident.alert_key));
    const single=await expect(owner,'/workspace/admin/audit?seq='+deniedAudit.rows[0].seq,undefined,200);
    assert.equal(single.rows.length,1);
    console.log('PASS: V2 scoped audit, separate export, denied-request tracking, threshold alert and isolated record lookup.');
    await expect(member,'/workspace/admin/v2/players',undefined,403);
    assert.deepEqual(scoped.servers.map(s=>s.id),[serverId]);
    assert.deepEqual(scoped.permissions,['live.read']);
    await group(owner,id,serverId,['live.read','penalty.read']);
    await expect(member,'/workspace/admin/v2/players?server='+secondServer,undefined,403);
    await expect(member,'/workspace/admin/v2/players/1147',undefined,200);
    for(const section of ['events','actions','titles','effects'])
        await expect(member,'/workspace/admin/v2/players/1147?section='+section,undefined,403);
    assert.ok(!(await expect(other,rosterRoute,undefined,200)).servers.some(s=>s.id===serverId));
    await group(owner,id,serverId,['warning.issue','warning.revoke','template.edit']);
    await expect(member,rosterRoute,undefined,403);
    const auth={Authorization:'Bearer '+enrollment.nodeToken};
    const eventsUrl=base+'/node/'+serverId+'/events';
    const nowEpoch=Math.floor(Date.now()/1000), eventBoot=randomUUID();
    const events=[`E\t1\t${nowEpoch}\tdeath\t31148\t31147`,`E\t2\t${nowEpoch}\tkill\t31147\t31148`,
        `E\t3\t${nowEpoch}\tround\t-\t-\tstarted`,`E\t4\t${nowEpoch}\twarhead\t-\t-\tactive`,
        `E\t5\t${nowEpoch}\tdecontamination\t-\t-\tevacuating`,`E\t6\t${nowEpoch}\tpower\t-\t-\t2`].join('\n');
    const sendEvents=events=>fetch(eventsUrl,{method:'POST',headers:{...auth,'Content-Type':'application/json'},body:JSON.stringify({boot:eventBoot,events})});
    assert.equal((await sendEvents(events)).status,204);
    assert.equal((await sendEvents(events)).status,204);
    assert.equal((await sendEvents(`E\t7\t${nowEpoch}\twarhead\t-\t-\tinvalid`)).status,400);
    const gameLogsRoute='/workspace/admin/game-logs';
    const killLogs=await expect(owner,gameLogsRoute+'?player=31147',undefined,200);
    const victimLogs=await expect(owner,gameLogsRoute+'?player=31148',undefined,200);
    assert.equal(killLogs.rows.length,1);
    assert.deepEqual(killLogs.rows,victimLogs.rows);
    assert.equal(killLogs.rows[0].kind,'kill');
    const stateLogs=await expect(owner,gameLogsRoute,undefined,200);
    assert.deepEqual(stateLogs.rows.filter(row=>row.state).map(row=>row.kind),['power','decontamination','warhead','round']);
    const joins=Array.from({length:102},(_,index)=>`E\t${index+8}\t${nowEpoch-1-Math.floor(index/2)}\tjoin\t31149\t-`);
    assert.equal((await sendEvents(joins.slice(0,60).join('\n'))).status,204);
    assert.equal((await sendEvents(joins.slice(60).join('\n'))).status,204);
    // A delayed game event has a greater database ID and an older occurrence time.
    assert.equal((await sendEvents(`E\t110\t${nowEpoch-500}\tleave\t31149\t-`)).status,204);
    const firstPage=await expect(owner,gameLogsRoute+'?player=31149',undefined,200);
    const secondPage=await expect(owner,gameLogsRoute+'?player=31149&before='+firstPage.next,undefined,200);
    assert.equal(firstPage.rows.length,100);
    assert.equal(secondPage.rows.length,3);
    assert.equal(secondPage.next,null);
    const timeline=[...firstPage.rows,...secondPage.rows];
    assert.equal(new Set(timeline.map(row=>row.id)).size,103);
    assert.deepEqual(timeline.map(row=>row.id),[...timeline].sort((a,b)=>Date.parse(b.at)-Date.parse(a.at)||b.id-a.id).map(row=>row.id));
    assert.equal(timeline.at(-1).kind,'leave');
    await expect(member,gameLogsRoute,undefined,403);
    await expect(other,gameLogsRoute+'?server='+serverId,undefined,403);
    const encodedRoom=Buffer.from('轻收容区 · 档案室').toString('base64');
    const extraEvents=['team\t32148\t-\t'+Buffer.from('team-A').toString('base64'),'admin\t32148\t-\ton',
        'invulnerable\t32148\t-\toff','zone\t32148\t-\tlight','kill\t32147\t32148\t'+encodedRoom];
    const frame=(index,fields)=>['E',index,nowEpoch,fields].join('\t');
    assert.equal((await sendEvents(extraEvents.map((fields,i)=>frame(111+i,fields)).join('\n'))).status,204);
    for(const invalid of ['zone\t32148\t-\tinvalid','admin\t32148\t1\ton','team\t32148\t-\tAA==','kill\t32148\t32148\t'+encodedRoom])
        assert.equal((await sendEvents(frame(116,invalid))).status,400);
    const locationLog=await expect(owner,gameLogsRoute+'?player=32148',undefined,200);
    assert.deepEqual(locationLog.rows.map(row=>row.kind),['kill','zone','invulnerable','admin','team']);
    assert.equal(locationLog.rows[0].state,'轻收容区 · 档案室');
    const important=await expect(owner,gameLogsRoute+'?view=important&player=32148',undefined,200);
    assert.deepEqual(important.rows.map(r=>r.kind),['kill','invulnerable','admin']);
    assert.equal((await expect(owner,gameLogsRoute+'?view=important&kind=zone',undefined,200)).rows.length,0);
    const importantJoins=await expect(owner,gameLogsRoute+'?view=important&player=31149',undefined,200);
    const importantTail=await expect(owner,gameLogsRoute+'?view=important&player=31149&before='+importantJoins.next,undefined,200);
    assert.deepEqual([...importantJoins.rows,...importantTail.rows],timeline);
    assert.equal(importantTail.rows.at(-1).kind,'leave');
    await expect(owner,gameLogsRoute+'?view=unknown',undefined,400);
    await expect(other,gameLogsRoute+'?view=important&server='+serverId,undefined,403);
    assert.deepEqual((await expect(owner,gameLogsRoute+'?view=all&player=32148',undefined,200)).rows,locationLog.rows);
    const latest=await (await fetch(base+'/node/'+serverId+'/policy',{headers:auth})).text();
    const badAck=await fetch(base+'/node/'+serverId+'/ack',{method:'POST',headers:{...auth,'Content-Type':'application/json'},
        body:JSON.stringify({boot:randomUUID(),digest:createHash('sha256').update(latest).digest('hex').toUpperCase(),telemetry:'malformed'})});
    assert.equal(badAck.status,400);
    const ownerAudit=await expect(owner,'/workspace/admin/audit?kind=workspace.group.update',undefined,200);
    assert.ok(ownerAudit.rows.some(row=>row.workspace_id===a.id&&row.ip));
    await gameFixture(serverId,enrollment.nodeToken).groupIds();
    const identity=nodeRoute+'identity';
    const activeAccount=(await expect(owner,identity,undefined,200)).accounts.find(r=>r.team===id);
    assert.ok(activeAccount);
    await expect(owner,'/workspace/admin/group',{id,action:'update',name:'Log reviewers',priority:1,servers:[serverId],permissions:['native.panel']},400);
    const nativeGroup=(await expect(owner,identity,{action:'group.create',name:'权限联动验收',title:[],panelAccess:true,rights:['bankick','teleport'],reservedSlot:true},200)).result;
    const binding={action:'member.save',uid:'926668',title:[{text:'巡查员',color:'#33FFFF'}],accountId:activeAccount.account,teamId:id,groupId:nativeGroup.id};
    await expect(owner,identity,{...binding,teamId:secondGroup.id},403);
    await expect(owner,identity,binding,200);
    await expect(owner,identity,{...binding,uid:'926669'},409);
    const commandsForMember=async()=>{
      const policy=await (await fetch(base+'/node/'+serverId+'/policy',{headers:auth})).text();
      const line=policy.split('\n').find(row=>row.startsWith('Q\tstation-identity-v2\t'));
      const record=Buffer.from(line.split('\t')[3],'base64').toString().split('\n').find(row=>row.startsWith(binding.uid+'\t'));
      const [,rights,title,panel,slot]=record.split('\t');
      assert.ok(Buffer.from(title,'base64').toString().includes('巡查员'));
      return {rights,panel,slot};
    };
    const noPrivileges={rights:'',panel:'0',slot:'0'};
    const bindingFixture=gameFixture(serverId,enrollment.nodeToken);
    const bindingState=async()=>(await expect(owner,identity,undefined,200)).delivery;
    assert.equal((await bindingState()).confirmed,false);
    assert.equal((await bindingState()).acknowledged_at,null,'malformed telemetry cannot create a receipt');
    const downloaded=await bindingFixture.policy();
    assert.equal((await bindingState()).issued,true);
    // Policy-only receipt. The separate onboarding scenario still needs a node with no live telemetry.
    const policyOnly=await fetch(base+'/node/'+serverId+'/ack',{method:'POST',headers:{...auth,'Content-Type':'application/json'},
        body:JSON.stringify({boot:bindingFixture.boot,digest:createHash('sha256').update(downloaded).digest('hex').toUpperCase()})});
    assert.equal(policyOnly.status,204);
    const validReceipt=await bindingState();
    assert.equal(validReceipt.confirmed,true);
    assert.ok(validReceipt.acknowledged_at);
    assert.deepEqual(await commandsForMember(),noPrivileges);
    const rankTest=async(priority,allow=true)=>expect(owner,'/workspace/admin/group',{id,action:'update',name:'Log reviewers',priority,servers:[serverId],permissions:allow?['member.moderate','warning.issue']:['warning.issue']},200);
    const targetTeam=await expect(owner,'/workspace/admin/group',{action:'create',name:'同级测试',priority:20,servers:[serverId],permissions:['live.read']},200);
    await expect(owner,'/workspace/admin/member',{action:'assign',group:targetTeam.id,email:second},200);
    const targetAccount=(await expect(owner,identity,undefined,200)).accounts.find(r=>r.team===targetTeam.id);
    await expect(owner,identity,{...binding,uid:'926669',accountId:targetAccount.account,teamId:targetTeam.id},200);
    const warnTarget=(player,status)=>expect(member,nodeRoute+'penalties',{kind:'warning',player,requestId:randomUUID(),original:'层级校验'},status);
    await rankTest(20);
    await warnTarget('926669',403);
    await rankTest(30);
    await warnTarget('926669',403);
    await rankTest(10,false);
    await warnTarget('926669',403);
    await rankTest(10);
    await warnTarget('926668',403);
    await warnTarget('926669',200);
    await expect(owner,'/workspace/admin/member',{action:'revoke',email:second},200);
    await expect(owner,'/workspace/admin/group',{action:'delete',id:targetTeam.id},200);
    console.log('PASS: no self or peer moderation, rank alone insufficient, explicit lower rank authorization.');
    await group(owner,id,serverId,['native.panel','native.reserved','live.kick','live.teleport']);
    assert.equal((await bindingState()).confirmed,false);
    assert.equal((await bindingState()).issued,false);
    assert.deepEqual(await commandsForMember(),{rights:'teleport',panel:'1',slot:'1'});
    await group(owner,id,serverId,['native.panel','live.kick','ban.issue']);
    assert.deepEqual(await commandsForMember(),{rights:'bankick',panel:'1',slot:'0'});
    await expect(owner,'/workspace/admin/member',{action:'revoke',email:staff},200);
    assert.deepEqual(await commandsForMember(),noPrivileges);
    await expect(owner,'/workspace/admin/member',{action:'assign',email:staff,group:id},200);
    assert.deepEqual(await commandsForMember(),noPrivileges);
    await expect(owner,'/workspace/admin/member',{action:'revoke',email:staff},200);
    await expect(owner,identity,{action:'group.delete',groupId:nativeGroup.id,revision:nativeGroup.revision},200);
    await group(owner,id,serverId,['warning.issue','warning.revoke','template.edit']);
    console.log('PASS: UID binding scope, unique account, rank 1 reserved, raw node policy, bankick intersection, revocation and title retention.');
    await expect(member,'/workspace/admin/overview',undefined,401);
    await expect(intruder,'/workspace/admin/overview',undefined,200);
    await expect(owner,'/api/platform/overview',undefined,403);
    await new Promise((resolve,reject)=>spawn(dotnet,[dll,'workspace-admin',first],{stdio:'inherit'}).on('exit',code=>code===0?resolve():reject(Error('Administrator promotion failed'))));
    await expect(owner,'/api/platform/overview',undefined,403);
    await expect(owner,'/workspace/login',{email:first,password,role:'platform'},200);
    await expect(owner,'/api/platform/overview',undefined,200);
    await expect(other,'/api/platform/workspaces',undefined,403);
    await expect(member,'/api/platform/workspaces',undefined,401);
    await expect(other,'/workspace/admin/audit?workspace='+a.id,undefined,403);
    const found=await expect(owner,'/api/platform/workspaces?q='+encodeURIComponent(second),undefined,200);
    assert.equal(found.workspaces.length,1);
    assert.equal(found.workspaces[0].id,b.id);
    assert.equal(found.workspaces[0].instances,1);
    assert.ok(!Object.hasOwn(found.workspaces[0],'entry_code'));
    const spaceDetail=await expect(owner,'/api/platform/workspaces/'+a.id,undefined,200);
    assert.deepEqual(spaceDetail.servers.map(row=>row.id),[serverId]);
    const scopedAudit=await expect(owner,'/workspace/admin/audit?workspace='+a.id,undefined,200);
    assert.ok(scopedAudit.rows.length&&scopedAudit.rows.every(row=>row.workspace_id===a.id));
    const checkedPlatform=await expect(owner,'/api/platform/overview',undefined,200);
    assert.equal(checkedPlatform.servers.find(server=>server.id===serverId).acknowledged_at,validReceipt.acknowledged_at);
    const settingsRoute='/workspace/admin/site-settings';
    const saveSettings=(account,snapshot,changes,status=200)=>expect(account,settingsRoute,
        {revision:snapshot.revision,policy:{...snapshot.policy,...changes}},status);
    await expect(other,settingsRoute,undefined,403);
    const defaultSite=await expect(owner,settingsRoute,undefined,200);
    assert.equal(defaultSite.policy.evidenceRetentionDays,0);
    await saveSettings(owner,defaultSite,{evidenceRetentionDays:-1},400);
    await saveSettings(owner,defaultSite,{evidenceRetentionDays:3651},400);
    await saveSettings(other,defaultSite,{siteName:'Access denied'},403);
    await saveSettings(owner,defaultSite,{passwordMinimum:7},400);
    await saveSettings(owner,defaultSite,{siteName:'内测管理中心',ownerRegistration:false,maintenance:true,nodeOfflineSeconds:90});
    try{
        await saveSettings(owner,defaultSite,{siteName:'Stale revision'},409);
        const publicSite=await expect(client(),'/workspace/site-profile',undefined,200);
        assert.equal(publicSite.siteName,'内测管理中心');
        assert.equal(publicSite.ownerRegistration,false);
        assert.equal(publicSite.maintenance,true);
        await expect(client(),'/workspace/login',{email:first,password,role:'owner'},503);
        const platformView=await expect(owner,'/api/platform/overview',undefined,200);
        assert.equal(platformView.servers.find(server=>server.id===serverId).node_online,true);
        assert.equal(platformView.servers.find(server=>server.id===secondServer).node_online,false);
        const settingsAudit=await expect(owner,'/api/reviews/audit?kind=site.settings.update',undefined,200);
        assert.ok(settingsAudit.some(entry=>entry.target==='site'&&entry.reason===''&&entry.before_data&&entry.after_data));
        const modifiedSite=await expect(owner,settingsRoute,undefined,200);
        assert.equal(modifiedSite.policy.nodeOfflineSeconds,90);
    }finally{
        const modifiedSite=await expect(owner,settingsRoute,undefined,200);
        await saveSettings(owner,modifiedSite,defaultSite.policy);
    }
    console.log('PASS: site settings authorization, validation, version conflicts, public branding, login maintenance, node policy and audit.');
    const otherNode=base+'/node/'+secondServer+'/';
    const otherAuth={Authorization:'Bearer '+otherEnrollment.nodeToken};
    await expect(other,'/api/servers/'+secondServer+'/process',{desired:'stopped'},200);
    assert.equal((await fetch(otherNode+'policy',{headers:{...otherAuth,'X-Station-Process-Owner':'managed'}})).status,200);
    const signals=()=>expect(owner,'/api/platform/alerts',undefined,200);
    assert.ok((await signals()).some(row=>row.server_id===secondServer&&row.code==='game_stale'));
    const reportProcess=async status=>assert.equal((await fetch(otherNode+'process',{method:'POST',
        headers:{...otherAuth,'Content-Type':'application/json'},body:JSON.stringify({status})})).status,204);
    await reportProcess('stopped');
    const stopped=await expect(owner,'/api/platform/workspaces/'+b.id,undefined,200);
    assert.ok(stopped.servers[0].confirmed_stopped);
    assert.ok(!(await signals()).some(row=>row.server_id===secondServer&&row.code==='game_stale'));
    const restartAlert=async()=>(await alertList(other)).find(row=>row.server_id===secondServer&&row.code==='restart_limit');
    await expect(other,'/api/servers/'+secondServer+'/process',{desired:'running'},200);
    await reportProcess('restart_limit');
    const firstIncident=await restartAlert();
    await alertAction(other,firstIncident,'acknowledge',204);
    await reportProcess('restart_limit');
    assert.ok((await restartAlert()).acknowledged_at);
    await reportProcess('running');
    assert.equal(await restartAlert(),undefined);
    await reportProcess('restart_limit');
    const recurrence=await restartAlert();
    assert.equal(recurrence.alert_key,firstIncident.alert_key);
    assert.notEqual(recurrence.occurrence,firstIncident.occurrence);
    assert.equal(recurrence.acknowledged_at,null);
    await alertAction(owner,firstIncident,'acknowledge',409);
    console.log('PASS: alerts respect workspace permissions, confirmations are audited once, repeated observations preserve confirmation and new incidents reopen.');
    await expect(other,'/workspace/admin/accounts',undefined,403);
    const otherAudit=await expect(other,'/workspace/admin/audit',undefined,200);
    assert.ok(otherAudit.rows.length&&otherAudit.rows.every(row=>row.workspace_id===b.id));
    await expect(other,'/workspace/admin/audit?server='+serverId,undefined,403);
    const listed=await expect(owner,'/workspace/admin/accounts?q='+encodeURIComponent(staff),undefined,200);
    assert.equal(listed.accounts.length,1);
    const staffAccount=listed.accounts[0];
    assert.equal(staffAccount.email,staff);
    assert.equal(staffAccount.member_scopes,1);
    assert.equal(staffAccount.owner_enabled,false);
    for(const key of ['salt','password_hash','token_hash'])assert.equal(Object.hasOwn(staffAccount,key),false);
    const mutate=(who,id,action,status=200,name)=>expect(who,'/workspace/admin/accounts/'+id,
        {action,name},status);
    await mutate(other,staffAccount.id,'disable',403);
    await mutate(owner,listed.currentAccount,'disable',409);
    await mutate(owner,staffAccount.id,'grant-admin');
    const deputy=client();
    await expect(deputy,'/workspace/login',{email:staff,password,role:'platform'},200);
    await expect(deputy,'/workspace/admin/accounts',undefined,200);
    await expect(deputy,'/api/reviews',undefined,403);
    await mutate(owner,staffAccount.id,'revoke-admin');
    await expect(deputy,'/workspace/admin/accounts',undefined,401);
    await mutate(owner,staffAccount.id,'grant-reviewer');
    await expect(deputy,'/workspace/login',{email:staff,password,role:'platform'},200);
    await expect(deputy,'/api/reviews',undefined,200);
    await expect(deputy,'/api/reviews/settings',undefined,403);
    await expect(deputy,'/workspace/admin/accounts',undefined,403);
    await mutate(owner,staffAccount.id,'revoke-reviewer');
    await expect(deputy,'/api/reviews',undefined,401);
    await expect(intruder,'/workspace/admin/overview',undefined,200);
    const staffOwner=client();
    await mutate(owner,staffAccount.id,'grant-owner');
    await expect(staffOwner,'/workspace/login',{email:staff,password,role:'owner'},200);
    await mutate(owner,staffAccount.id,'revoke-owner');
    await expect(staffOwner,'/workspace/admin/overview',undefined,401);
    await expect(intruder,'/workspace/admin/overview',undefined,200);
    await mutate(owner,staffAccount.id,'signout');
    await expect(intruder,'/workspace/admin/overview',undefined,401);
    await expect(intruder,'/workspace/login',{email:staff,password,role:'member'},200);
    await mutate(owner,staffAccount.id,'disable');
    await expect(intruder,'/workspace/admin/overview',undefined,401);
    const disabled=await expect(owner,'/workspace/admin/accounts?q='+encodeURIComponent(staff)+'&status=disabled',undefined,200);
    assert.equal(disabled.accounts[0].sessions,0);
    await mutate(owner,staffAccount.id,'enable');
    await expect(intruder,'/workspace/login',{email:staff,password,role:'member'},200);
    const secondLookup=await expect(owner,'/workspace/admin/accounts?q='+encodeURIComponent(second),undefined,200);
    await mutate(owner,secondLookup.accounts[0].id,'rename',200,'Renamed test owner');
    const audit=await expect(owner,'/api/reviews/audit?kind=account.disable',undefined,200);
    assert.ok(audit.some(row=>row.target===staffAccount.id),'account operation must be audited');
    const filteredAudit=await expect(owner,'/workspace/admin/audit?kind=account.disable&player='+staffAccount.id,undefined,200);
    assert.equal(filteredAudit.rows.length,1);
    assert.ok(filteredAudit.rows[0].actor_name&&filteredAudit.rows[0].before_data&&filteredAudit.rows[0].after_data);
    console.log('PASS: account directory, role grants and revocation, session invalidation, suspension, activation and auditing.');
    const hiddenPeer=randomUUID();
    await expect(other,'/workspace/admin/server',{serverId:hiddenPeer,name:'其他服主同游戏',game:'classified'},201);
    await expect(other,'/api/servers/'+hiddenPeer+'/penalties',{...warn,requestId:randomUUID(),original:'不应跨空间展示'},200);
    const reviewing=await expect(owner,archiveRoute,undefined,200);
    assert.equal(reviewing.scope,'site');
    assert.ok(reviewing.rows.some(row=>row.original==='不应跨空间展示'));
    const submitter=client();
    await expect(submitter,'/workspace/login',{email:first,password,role:'owner'},200);
    await verifyFleet(owner,submitter,other,staffAccount.id,staff);
    const originalBan=await expect(submitter,nodeRoute+'penalties',{...warn,kind:'ban',original:'本服处置',player:'32148',requestId:randomUUID()},200);
    const settings=await expect(owner,'/api/reviews/settings',undefined,200);
    await expect(owner,'/api/reviews/settings',{permanent:settings.permanent,temporary:settings.temporary,appealGroup:'QQ 1147'},200);
    const proposalPolicy=await gameFixture(serverId,enrollment.nodeToken).policy();
    const banLine=proposalPolicy.split('\n').find(line=>line.endsWith('\t'+originalBan.id));
    assert.match(Buffer.from(banLine.split('\t')[2],'base64').toString(),/本服处置\nExpires: Never\nAppeal: QQ 1147/);
    const ack=await fetch(base+'/node/'+serverId+'/ack',{method:'POST',headers:{...auth,'Content-Type':'application/json'},
        body:JSON.stringify({boot:randomUUID(),digest:createHash('sha256').update(proposalPolicy).digest('hex').toUpperCase()})});
    assert.equal(ack.status,204);
    const proposal=await expect(submitter,nodeRoute+'proposals',{localBanId:originalBan.id,requestId:randomUUID(),
        description:'核查本回合事件',seconds:3600,note:'请结合现场记录审核',
        screenshot:'iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAALSURBVBhXY2BABwAAEgABp3qZbgAAAABJRU5ErkJggg=='},200);
    const reviewPath='/api/reviews/'+proposal.id;
    await expect(other,reviewPath,undefined,403);
    await expect(other,reviewPath+'/evidence',undefined,403);
    const review=await expect(owner,reviewPath,undefined,200);
    assert.equal(review.log_status,'reported_events');
    assert.equal(JSON.parse(review.game_log)[0].state,'轻收容区 · 档案室');
    assert.deepEqual(review.audit.map(item=>item.operation),['proposal.submit','evidence.upload']);
    await expect(submitter,'/workspace/logout',{},204);
    await expect(owner,'/workspace/logout',{},204);
    await expect(owner,'/workspace/admin/overview',undefined,401);
    const legacyServer=randomUUID();
    const legacyToken=await new Promise((resolve,reject)=>{
        const child=spawn(dotnet,[dll,'provision',legacyServer,'Legacy smoke test','Legacy D.3 owner','owner','classified']);
        let printed='';
        child.stdout.on('data',chunk=>{printed+=chunk;});
        child.on('error',reject);
        child.on('exit',code=>code===0?resolve(printed.trim()):reject(Error('Legacy provisioning failed')));
    });
    const legacy={omitHeader:true,bearer:legacyToken};
    const legacyClient=client();
    assert.equal((await expect(legacyClient,'/api/servers',undefined,200,legacy))[0].id,legacyServer);
    await expect(legacyClient,'/api/servers/'+legacyServer+'/penalties',{requestId:randomUUID(),kind:'warning',
        player:'1147@classified',original:'D.3 legacy compatibility'},200,legacy);
    console.log('PASS: SMTP verification, three roles, optional shortcut, group scopes, session revocation, platform authorization and node package.');
    if(exe) {
        await browserCheck(gameFixture(serverId,enrollment.nodeToken),false,b.code);
        console.log('PASS: browser role flows, responsive navigation, setup checklist, live controls, presets and platform account controls.');
    }
    const sessions=await expect(other,'/workspace/admin/sessions',undefined,200);
    assert.ok(sessions[0].current);
    assert.ok(!Object.hasOwn(sessions[0],'token_hash'));
    const device=client();
    await expect(device,'/workspace/login',{email:second,password,role:'owner'},200);
    const moreSessions=await expect(other,'/workspace/admin/sessions',undefined,200);
    const target=moreSessions.find(row=>!row.current);
    await expect(other,'/workspace/admin/sessions/'+target.session_id+'/revoke',{},204);
    await expect(device,'/workspace/admin/overview',undefined,401);
    const credential='/workspace/admin/nodes/'+serverId+'/credential';
    await expect(owner,'/workspace/login',{email:first,password,role:'owner'},200);
    const twins=gameFixture(serverId,enrollment.nodeToken);
    await twins.report(await twins.policy(),'',['同名','同名']);
    const byName=async text=>(await expect(owner,gameLogsRoute+'?nickname='+encodeURIComponent(text),undefined,200)).rows;
    const pair=await byName('同名');
    assert.equal(pair.length,1);
    assert.equal(pair[0].nickname,'同名');
    assert.equal(pair[0].other_nickname,'同名');
    assert.notEqual(pair[0].player,pair[0].other_player);
    await twins.report(await twins.policy(),'',['<color=red>改名</color>\u202E','同名']);
    const changed=await byName('改名');
    const people='/workspace/admin/v2/players';
    const readPlayers=async suffix=>expect(owner,people+suffix,undefined,200);
    const matches=await readPlayers('?q='+encodeURIComponent('同名'));
    assert.deepEqual(matches.rows.map(p=>p.uid).sort(),['31147','31148']);
    assert.equal(matches.rows.find(p=>p.uid==='31147').nickname,'改名');
    assert.equal(matches.rows.find(p=>p.uid==='31148').warnings,0);
    assert.ok((await readPlayers('/31147')).aliases.some(r=>r.nickname==='同名'));
    const attacker=await readPlayers('/31147?section=events');
    const victim=await readPlayers('/31148?section=events');
    assert.equal(attacker.rows.find(r=>r.kind==='kill').id,victim.rows.find(r=>r.kind==='kill').id);
    assert.equal((await expect(other,people+'?q=31147',undefined,200)).rows.length,0);
    await expect(other,people+'/31147',undefined,404);
    await expect(owner,people+'/not-a-uid',undefined,400);
    assert.equal(changed[0].nickname,'改名');
    assert.equal(changed[0].id,pair[0].id);
    assert.equal(changed[0].player,pair[0].player);
    assert.equal((await expect(other,gameLogsRoute+'?nickname='+encodeURIComponent('改名'),undefined,200)).rows.length,0);
    console.log('PASS: duplicate names, rename, rich-text removal and tenant-scoped name search preserve UID identity.');
    await expect(other,credential,undefined,403);
    const groupRoute='/workspace/admin/ban-groups';
    await expect(other,groupRoute,{name:'越权组',servers:[serverId]},403);
    const peerServer=randomUUID();
    const peerEnrollment=await expect(owner,'/workspace/admin/server',{serverId:peerServer,name:'同服主机房',game:'classified'},201);
    const host=await expect(owner,'/workspace/admin/hosts',{name:'共享物理机'},200);
    await expect(other,'/workspace/admin/nodes/'+secondServer+'/host',{nodeId:host.id},403);
    await expect(owner,'/workspace/admin/nodes/'+serverId+'/host',{nodeId:host.id},200);
    await expect(owner,'/workspace/admin/nodes/'+peerServer+'/host',{nodeId:host.id},200);
    const inventory=await expect(owner,'/workspace/admin/hosts',undefined,200);
    assert.equal(inventory.find(node=>node.id===host.id).instances,2);
    const {id:banGroup}=await expect(owner,groupRoute,{name:'内测封禁组',servers:[serverId,peerServer]},200);
    const groupPolicy='/workspace/admin/ban-groups/'+banGroup+'/penalties';
    await expect(other,groupPolicy,{action:'ban',requestId:randomUUID(),player:'1147@classified',original:'越权'},404);
    const groupBan=await expect(owner,groupPolicy,{action:'ban',requestId:randomUUID(),player:'1147',original:'组封禁'},200);
    for(let i=0;i<26;i++)await expect(owner,'/api/servers/'+peerServer+'/penalties',{...warn,requestId:randomUUID(),original:'档案分页 '+i},200);
    const archivePage=await expect(owner,archiveRoute,undefined,200);
    assert.equal(archivePage.rows.length,25);
    assert.ok(archivePage.next);
    const after=await expect(owner,archiveRoute+'&'+new URLSearchParams({beforeAt:archivePage.next.at,beforeId:archivePage.next.id}),undefined,200);
    const archiveRows=[...archivePage.rows,...after.rows];
    assert.equal(archiveRows.length,29);
    assert.equal(new Set(archiveRows.map(row=>row.id)).size,archiveRows.length);
    assert.ok(archiveRows.some(row=>row.id===groupBan.id));
    assert.ok(!archiveRows.some(row=>row.original==='不应跨空间展示'));
    for(let i=0;i<26;i++)await expect(owner,'/api/servers/'+peerServer+'/penalties',{...warn,player:'722'+String(i).padStart(2,'0'),requestId:randomUUID()},200);
    const directoryPage=await expect(owner,directoryRoute+'&q=722',undefined,200);
    assert.equal(directoryPage.rows.length,25);
    const olderPlayers=await expect(owner,directoryRoute+'&q=722&'+new URLSearchParams({beforeAt:directoryPage.next.at,beforeGame:directoryPage.next.game,beforePlayer:directoryPage.next.player}),undefined,200);
    assert.equal(olderPlayers.rows.length,1);
    assert.equal(new Set([...directoryPage.rows,...olderPlayers.rows].map(row=>row.player)).size,26);
    const filteredDirectory=await expect(owner,directoryRoute+'&q=1147',undefined,200);
    assert.equal(filteredDirectory.rows[0].warnings,27);
    assert.equal(filteredDirectory.rows[0].bans,2);
    console.log('PASS: player archive scopes across authorized servers, hides unrelated tenants, and paginates without duplicate records.');
    const policyText=async(server,token)=>(await fetch(base+'/node/'+server+'/policy',{headers:{Authorization:'Bearer '+token}})).text();
    assert.ok((await policyText(peerServer,peerEnrollment.nodeToken)).includes(groupBan.id));
    const ordered=(await policyText(serverId,enrollment.nodeToken)).split('\n');
    const matchingBans=ordered.filter(line=>line.includes(groupBan.id)||line.includes(ban.id));
    assert.equal(matchingBans.length,2);
    assert.ok(matchingBans[0].includes(groupBan.id)&&matchingBans[1].includes(ban.id));
    await expect(owner,nodeRoute+'revoke',{penaltyId:groupBan.id},404);
    await expect(owner,groupPolicy,{action:'revoke',penaltyId:groupBan.id},200);
    assert.ok(!(await policyText(peerServer,peerEnrollment.nodeToken)).includes(groupBan.id));
    assert.ok((await policyText(serverId,enrollment.nodeToken)).includes(ban.id));
    await verifyLiveSessions(serverId,enrollment.nodeToken);
    {
        const peer='/api/servers/'+peerServer+'/';
        const admin='/workspace/admin/';
        const invitation=await expect(owner,nodeRoute+'cooperation',{action:'invite',destination:peerServer},200);
        await expect(owner,peer+'cooperation',{action:'accept',invite:invitation.invite},200);
        const {scope}=await expect(owner,nodeRoute+'ban-scope',undefined,200);
        assert.deepEqual(new Set(scope.servers),new Set([serverId,peerServer]));
        const team={action:'create',name:'按合作组授权',servers:[],syncGroups:[scope.group],permissions:['penalty.read','ban.issue']};
        await expect(other,admin+'group',team,403);
        const granted=await expect(owner,admin+'group',team,200);
        await expect(owner,admin+'member',{action:'assign',email:staff,group:granted.id},200);
        const mod=client();
        await expect(mod,'/workspace/login',{email:staff,password,role:'member',entry:a.code},200);
        const visible=async()=>new Set((await expect(mod,admin+'overview',undefined,200)).servers.map(s=>s.id));
        assert.deepEqual(await visible(),new Set(scope.servers));
        const req={server:serverId,player:'91234'};
        await expect(mod,admin+'community',{...req,action:'apply'},200);
        const pending=(await expect(owner,admin+'community?view=requests&server='+serverId,undefined,200))[0];
        await expect(mod,admin+'community',{...req,action:'approve',account:pending.account},403);
        await expect(owner,admin+'community',{...req,action:'approve',account:pending.account},200);
        const memberRank=await expect(mod,admin+'community?view=rank&days=7&server='+serverId,undefined,200);
        assert.ok(memberRank.some(row=>row.uid===req.player));
        for(const action of ['track','untrack']){
            await expect(mod,admin+'community',{...req,action},403);
        }
        const local={kind:'ban',player:'891020',duration:'1d30h',original:'本服测试',requestId:randomUUID()};
        await expect(mod,nodeRoute+'penalties',local,200);
        const issue={...local,requestId:randomUUID(),player:'891021',original:'合作组测试',cooperation:scope};
        await expect(mod,nodeRoute+'penalties',issue,403);
        const records=async basePath=>(await expect(owner,basePath+'penalties?browse=1&q=89102',undefined,200)).rows;
        assert.equal((await records(peer)).length,0);
        assert.equal((await records(nodeRoute)).length,1);
        const change=async(permissions,servers=[],syncGroups=[scope.group])=>expect(owner,admin+'group',
            {...team,id:granted.id,action:'update',permissions,servers,syncGroups},200);
        const keys=[...team.permissions,'ban.sync'];
        await change(keys,[serverId],[]);
        await expect(mod,nodeRoute+'penalties',issue,403);
        await change(keys);
        const guest=randomUUID();
        const guestRoute='/api/servers/'+guest+'/';
        await expect(other,admin+'server',{serverId:guest,name:'合作方游戏服',game:'classified'},201);
        await expect(mod,admin+'community?view=rank&server='+guest,undefined,403);
        const external=await expect(owner,nodeRoute+'cooperation',{action:'invite',destination:guest},200);
        await expect(other,guestRoute+'cooperation',{action:'accept',invite:external.invite},200);
        assert.deepEqual(await visible(),new Set(scope.servers));
        assert.deepEqual((await expect(mod,nodeRoute+'ban-scope',undefined,200)).scope.servers,scope.servers);
        await expect(mod,guestRoute+'penalties',undefined,403);
        const protectedPeer=gameFixture(peerServer,peerEnrollment.nodeToken);
        await protectedPeer.report(await protectedPeer.policy());
        const sourceFixture=gameFixture(serverId,enrollment.nodeToken);
        await sourceFixture.report(await sourceFixture.policy(),'',['测试','正常'],{unprotected:true});
        const protectedRequest={...issue,player:'31148',requestId:randomUUID(),original:'合作保护测试'};
        await expect(mod,nodeRoute+'penalties',protectedRequest,403);
        assert.equal((await expect(owner,nodeRoute+'penalties?browse=1&q='+encodeURIComponent(protectedRequest.original),undefined,200)).rows.length,0);
        await expect(mod,nodeRoute+'penalties',{...issue,cooperation:{...scope,servers:[serverId]}},409);
        const issued=await expect(mod,nodeRoute+'penalties',issue,200);
        assert.equal((await expect(mod,nodeRoute+'penalties',issue,200)).id,issued.id);
        await expect(mod,nodeRoute+'penalties',{...issue,cooperation:undefined},409);
        const copies=await records(peer);
        assert.equal(copies.length,1);
        assert.equal(copies[0].coop_batch,issued.id);
        assert.equal(copies[0].expires,(await records(nodeRoute)).find(x=>x.id===issued.id).expires);
        assert.ok((await policyText(peerServer,peerEnrollment.nodeToken)).includes(copies[0].id));
        const release={penaltyId:issued.id,cooperation:scope};
        assert.equal((await expect(other,guestRoute+'penalties?browse=1&q=891021',undefined,200)).rows.length,0);
        await expect(other,guestRoute+'cooperation',{action:'leave'},200);
        await expect(mod,nodeRoute+'revoke',release,403);
        await change([...keys,'ban.revoke']);
        const extra=randomUUID(),extraRoute='/api/servers/'+extra+'/';
        await expect(owner,admin+'server',{serverId:extra,name:'新增合作服',game:'classified'},201);
        const inviteExtra=await expect(owner,nodeRoute+'cooperation',{action:'invite',destination:extra},200);
        await expect(owner,extraRoute+'cooperation',{action:'accept',invite:inviteExtra.invite},200);
        assert.ok((await visible()).has(extra));
        assert.equal((await records(extraRoute)).length,0);
        await expect(mod,nodeRoute+'penalties',{...issue,requestId:randomUUID()},409);
        await expect(mod,nodeRoute+'revoke',release,409);
        await expect(mod,nodeRoute+'revoke',{...release,cooperation:(await expect(mod,nodeRoute+'ban-scope',undefined,200)).scope},409);
        await expect(owner,extraRoute+'cooperation',{action:'leave'},200);
        await expect(owner,peer+'cooperation',{action:'disable'},200);
        assert.deepEqual(await visible(),new Set([serverId]));
        await expect(mod,peer+'penalties',undefined,403);
        await expect(mod,nodeRoute+'revoke',release,403);
        assert.ok(!(await records(peer))[0].revoked);
        await expect(owner,peer+'cooperation',{action:'enable'},200);
        await change([...keys,'ban.revoke'],[serverId]);
        await expect(mod,nodeRoute+'revoke',release,200);
        assert.ok((await records(peer))[0].revoker_name);
        assert.ok(!(await policyText(peerServer,peerEnrollment.nodeToken)).includes(copies[0].id));
        await expect(owner,peer+'cooperation',{action:'leave'},200);
        assert.deepEqual(await visible(),new Set([serverId]));
        await expect(owner,nodeRoute+'cooperation',{action:'leave'},200);
        assert.deepEqual(await visible(),new Set([serverId]));
        assert.equal((await expect(owner,admin+'overview',undefined,200)).groups.find(g=>g.id===granted.id).sync_groups.length,0);
        await expect(owner,admin+'member',{action:'revoke',email:staff},200);
        await expect(owner,admin+'group',{action:'delete',id:granted.id},200);
        console.log('PASS: dynamic cooperation grants, scoped bans, policy delivery, revocation, pause and departure.');
    }
    const entryAt=Math.floor(Date.now()/1000)-300;
    const edge=(seq,offset,kind)=>'E\t'+(5000+seq)+'\t'+(entryAt+offset)+'\t'+kind+'\t91234\t-';
    const log=[edge(1,0,'join'),edge(2,1,'team')+'\t'+Buffer.from('设施').toString('base64'),
        edge(3,180,'leave'),edge(4,200,'join')].join('\n');
    assert.equal((await sendEvents(log)).status,204);
    assert.equal((await sendEvents(log)).status,204);
    const visits=await readPlayers('/91234?section=sessions');
    assert.equal(visits.rows.length,2);
    assert.equal(visits.rows[0].exited,null);
    assert.equal(visits.rows[1].team,'设施');
    const rank=await expect(owner,'/workspace/admin/community?view=rank&server='+serverId,undefined,200);
    assert.equal(rank.find(x=>x.uid==='91234').seconds,180);
    assert.equal(Date.parse(visits.rows[1].exited)-Date.parse(visits.rows[1].entered),180000);
    const range=new URLSearchParams({from:new Date((entryAt+30)*1000).toISOString(),until:new Date((entryAt+60)*1000).toISOString()});
    assert.equal((await readPlayers('/91234?section=sessions&'+range)).rows.length,1);
    assert.equal((await readPlayers('?q=91234&penalty=clean')).rows.length,1);
    assert.ok((await readPlayers('/31147?section=actions')).rows.some(r=>r.operation==='warning.create'));
    await twins.groupIds();
    await expect(owner,nodeRoute+'identity',{action:'member.save',uid:'91234',title:[{text:'专属',color:'#33FFFF'}]},200);
    const title=(await readPlayers('/91234?section=titles')).rows[0];
    assert.equal(title.custom,true);
    assert.equal(title.panel,false);
    assert.deepEqual(title.rights,[]);
    assert.equal(JSON.parse(title.title)[0].text,'专属');
    await expect(owner,nodeRoute+'automation',{enabled:true},200);
    await expect(owner,nodeRoute+'rules',{action:'create',threshold:1,disposition:'ban',seconds:600},200);
    const triggered=await expect(owner,nodeRoute+'penalties',{kind:'warning',player:'91234',requestId:randomUUID(),original:'阈值测试'},200);
    const effects=await readPlayers('/91234?section=effects');
    assert.ok(effects.rows.some(r=>r.action==='ban'&&r.outcome==='registered'&&r.count_at_trigger===1));
    assert.equal((await readPlayers('/91234')).summary.warnings,1);
    await expect(owner,nodeRoute+'revoke',{penaltyId:triggered.id,player:'1147'},409);
    await expect(owner,nodeRoute+'revoke',{penaltyId:triggered.id,expectedActor:randomUUID()},409);
    await expect(owner,nodeRoute+'revoke',{penaltyId:triggered.id},200);
    const afterRevocation=await readPlayers('/91234');
    assert.equal(afterRevocation.summary.warnings,0);
    assert.equal(afterRevocation.summary.bans,1,'revoking a warning leaves its completed automatic ban intact');
    console.log('PASS: V2 alias lookup, clean directory, event pairs, visit overlap, missing leave, title without rights, scoped actions and permission isolation.');
    {
        const route='/workspace/admin/branches',peer='/api/servers/'+peerServer+'/';
        const info=()=>expect(owner,route,undefined,200);
        const group=await expect(owner,nodeRoute+'identity',{action:'group.create',name:'统一管理',title:[{text:'执勤'}],panelAccess:true,rights:['bankick'],reservedSlot:true},200);
        await expect(owner,nodeRoute+'identity',{action:'member.save',uid:'911122',groupId:group.result.id,title:[]},200);
        const data=JSON.stringify({groups:[{number:62105,tag:'原生值班',rights:['teleport'],reservedSlot:false,panel:true,invalid:false,uids:['911123','911124']}],bans:[],issues:[],issueCount:0});
        await expect(client(),'/node/'+serverId+'/native-inventory',{stamp:createHash('sha256').update(data).digest('hex').toUpperCase(),data},200,{bearer:enrollment.nodeToken});
        await gameFixture(peerServer,peerEnrollment.nodeToken).groupIds();
        await expect(owner,peer+'identity',{action:'member.save',uid:'911124',title:[{text:'保留本服'}]},200);
        const team=await expect(owner,'/workspace/admin/group',{action:'create',name:'分服组权限',servers:[serverId],permissions:['penalty.read','ban.issue']},200);
        const effective=async()=> (await expect(owner,'/workspace/admin/overview',undefined,200)).groups.find(g=>g.id===team.id).effective_servers;
        const plan={name:'分服验收',leader:serverId,servers:[serverId,peerServer],features:['web','admins','titles','native','bans','native_bans','warnings','rules','templates','hours'],action:'preview'};
        await expect(owner,route,{...plan,features:['native_bans']},400);
        await expect(other,route,plan,403);
        await expect(owner,route,{...plan,servers:[serverId,secondServer]},403);
        await expect(owner,route,{...plan,servers:[serverId]},400);
        const preview=await expect(owner,route,plan,200);
        assert.ok(preview.preview.find(s=>s.id===peerServer).inherited.includes('911122'));
        assert.ok(!(await info()).groups.length);
        await expect(owner,route,{...plan,action:'save',stamp:'stale'},409);
        const {id}=await expect(owner,route,{...plan,action:'save',stamp:preview.stamp},200);
        await expect(owner,route,plan,409);
        const titles=async()=>(await expect(owner,peer+'identity',undefined,200)).inherited;
        assert.ok((await titles()).some(m=>m.uid==='911122'&&m.panel_access&&m.rights.includes('bankick')));
        const identity=Buffer.from((await policyText(peerServer,peerEnrollment.nodeToken)).split('\n').find(r=>r.startsWith('Q\tstation-identity-v2')).split('\t')[3],'base64').toString();
        assert.ok(identity.includes('911122\tbankick\t'));
        assert.ok(identity.includes('911123\tteleport\t')&&!identity.includes('911124\tteleport\t'));
        assert.deepEqual(new Set(await effective()),new Set(plan.servers));
        const board=await expect(owner,'/workspace/admin/community?view=rank&server='+peerServer,undefined,200);
        assert.equal(board.find(r=>r.uid==='91234').seconds,180);
        const local={player:'99117',kind:'ban',original:'跨分服封禁',duration:'23m',requestId:randomUUID()};
        await expect(owner,nodeRoute+'penalties',local,409);
        local.branchStamp=(await expect(owner,nodeRoute+'ban-scope',undefined,200)).branchStamp;
        const origin=await expect(owner,nodeRoute+'penalties',local,200);
        await expect(owner,nodeRoute+'penalties',local,200);
        const bans=async s=>(await expect(owner,s+'penalties?browse=1&q=99117',undefined,200)).rows;
        const remote=await bans(peer);
        assert.equal(remote.length,1);
        assert.equal(remote[0].branch_batch,origin.id);
        assert.equal((await bans(nodeRoute))[0].expires,remote[0].expires);
        for(let poll=0;poll<2;poll++){
            const policy=await policyText(peerServer,peerEnrollment.nodeToken);
            assert.equal(policy.split('\n').filter(line=>line.endsWith('\t'+remote[0].id)).length,1,'active branch ban is replayed exactly once in each fresh policy');
        }
        await expect(owner,peer+'revoke',{player:local.player,penaltyId:remote[0].id},200);
        assert.ok(!(await policyText(peerServer,peerEnrollment.nodeToken)).includes(remote[0].id),'reconnecting peer must not enforce a revoked ban');
        assert.ok((await bans(nodeRoute))[0].revoked);
        const scope=(await policyText(serverId,enrollment.nodeToken)).split('\n').find(s=>s.startsWith('Q\tstation-native-bans-v1\t')).split('\t')[2];
        assert.equal(scope,id.replaceAll('-','')+'.1');
        const atSec=Math.floor(Date.now()/1000),nativeBoot=randomUUID();
        const until=BigInt(atSec+3600)*10000000n+116444736000000007n;
        const reasonHash=createHash('sha256').update('原生测试').digest('hex').toUpperCase();
        const report=async(index,uid,stamp=scope)=>{
            const e=['E',index,atSec,'native_ban',uid,'-',stamp+':'+until+':'+Buffer.from('原生测试').toString('base64')+':'+reasonHash].join('\t');
            const resp=await fetch(base+'/node/'+serverId+'/events',{method:'POST',
                headers:{Authorization:'Bearer '+enrollment.nodeToken,'Content-Type':'application/json'},
                body:JSON.stringify({boot:nativeBoot,events:e})});
            assert.equal(resp.status,204,await resp.text());
        };
        const nativeRows=async(s,uid)=>(await expect(owner,s+'penalties?browse=1&q='+uid,undefined,200)).rows;
        await report(1,99118);
        await report(1,99118);
        await report(2,99118);
        const copies=await nativeRows(peer,99118);
        assert.equal(copies.length,1);
        assert.equal(copies[0].branch_batch,(await nativeRows(nodeRoute,99118))[0].id);
        assert.equal(Date.parse(copies[0].expires),(atSec+3600)*1000);
        await report(3,911122);
        assert.equal((await nativeRows(peer,911122)).length,0,'protected UID');
        await report(4,99119,scope.replace(/\.1$/,'.2'));
        assert.equal((await nativeRows(peer,99119)).length,0,'stale branch scope');
        const sourceGame=gameFixture(serverId,enrollment.nodeToken), otherGame=gameFixture(peerServer,peerEnrollment.nodeToken);
        await sourceGame.report(await sourceGame.policy());
        await otherGame.report(await otherGame.policy());
        const releaseKey='Q\tstation-native-release-v1\t'+copies[0].branch_batch+'\t';
        const readRelease=async()=> (await expect(owner,'/workspace/admin/community?view=bans&branch='+id+'&q=99118',undefined,200)).rows[0].native_release;
        assert.equal(await readRelease(),'active');
        assert.ok(!(await sourceGame.policy()).includes(releaseKey));
        await expect(owner,peer+'revoke',{player:'99118',penaltyId:copies[0].id},200);
        const success='U\t'+copies[0].branch_batch+'\tremoved\n';
        const otherPayload=await otherGame.policy();
        assert.ok(!otherPayload.includes(releaseKey));
        await otherGame.report(otherPayload,success);
        assert.equal(await readRelease(),'pending');
        const releasePayload=await sourceGame.policy();
        assert.ok(releasePayload.includes(releaseKey+sourceGame.boot+':99118:'+until+':'+reasonHash+'\n'));
        await sourceGame.report(releasePayload,success);
        assert.equal(await readRelease(),'removed');
        assert.ok(!(await sourceGame.policy()).includes(releaseKey));
        await sourceGame.report(await sourceGame.policy(),'U\t'+copies[0].branch_batch+'\tfailed\n');
        assert.equal(await readRelease(),'removed','duplicate receipt cannot change confirmed result');
        await report(5,99118);
        assert.ok((await nativeRows(nodeRoute,99118))[0].revoked);
        assert.equal((await nativeRows(peer,99118)).length,1,'replay must not undo revocation');
        assert.ok(!(await sourceGame.policy()).includes(releaseKey));
        console.log('PASS: native ban fan-out, protected player, stale scope, replay and revocation.');
        const readNative=async uid=>(await expect(owner,'/workspace/admin/community?view=bans&server='+serverId+'&uid='+uid,undefined,200)).rows[0];
        await report(6,991181);await report(7,991182);
        for(const uid of [991181,991182]){
            const current=await readNative(uid);
            assert.equal(current.player.split('@')[0],String(uid));
            await expect(owner,nodeRoute+'revoke',{player:String(uid),penaltyId:current.id},200);
        }
        const firstRelease=await sourceGame.policy();
        const secondRelease=await sourceGame.policy();
        assert.match(firstRelease,/:991181:/);
        assert.match(secondRelease,/:991182:/);
        const secondBatch=(await readNative(991182)).branch_batch;
        await sourceGame.report(secondRelease,'U\t'+secondBatch+'\tfailed\n');
        const failed=await readNative(991182);
        assert.equal(failed.native_release,'failed');
        const retryRelease={action:'ban.retry',server:serverId,penaltyId:secondBatch,attempt:failed.release_attempt,reason:'核对来源服后重试'};
        await expect(owner,'/workspace/admin/community',retryRelease,200);
        await expect(owner,'/workspace/admin/community',retryRelease,409);
        const retryPayload=await sourceGame.policy();
        const nextAttempt=(await readNative(991182)).release_attempt;
        assert.notEqual(nextAttempt,secondBatch);
        assert.ok(retryPayload.includes(nextAttempt));
        await sourceGame.report(retryPayload,'U\t'+secondBatch+'\tremoved\n');
        assert.equal((await readNative(991182)).native_release,'pending');
        await sourceGame.report(await sourceGame.policy(),'U\t'+nextAttempt+'\tconflict\n');
        assert.equal((await readNative(991182)).native_release,'conflict');
        await expect(owner,'/workspace/admin/community',{...retryRelease,attempt:nextAttempt},409);
        console.log('PASS: pending native ban rotation, controlled retry, late receipts and conflict handling.');
        await expect(owner,peer+'templates',{action:'create',tag:'同步验证',body:'共享模板',kind:'ban'},200);
        assert.ok((await expect(owner,nodeRoute+'templates',undefined,200)).some(t=>t.tag==='同步验证'));
        assert.ok((await expect(owner,peer+'rules',undefined,200)).some(t=>t.action==='ban'));
        const w=await expect(owner,nodeRoute+'penalties',{player:'911144',kind:'warning',original:'警告同步',requestId:randomUUID()},200);
        assert.ok((await expect(owner,peer+'warnings',undefined,200)).some(x=>x.id===w.id));
        await expect(owner,route,{id,action:'pause',revision:1},200);
        assert.equal((await titles()).length,0);
        assert.deepEqual(await effective(),[serverId]);
        await expect(owner,route,{id,action:'resume',revision:1},409);
        await expect(owner,route,{id,action:'resume',revision:2},200);
        assert.ok((await titles()).length>0);
        await expect(owner,route,{id,action:'delete',revision:3},200);
        assert.equal((await titles()).length,0);
        console.log('PASS: branch scope, preview, policy, linked bans, templates, rules, warnings, hours, pause and removal.');
    }
    const current=await expect(owner,credential,undefined,200);
    if(process.env.STATION_SETUP_TEST){
        const settingsRoute='/workspace/admin/server/'+serverId;
        const server=async()=>(await expect(owner,'/workspace/admin/overview',undefined,200)).servers.find(r=>r.id===serverId);
        let revision=(await server()).deploy_revision;
        const save=async(mode)=>{revision=(await expect(owner,settingsRoute+'/deployment',{deployRevision:revision,mode,gamePort:9901},200)).revision};
        const issue=async()=>Buffer.from(await expect(owner,settingsRoute+'/installer',{deployRevision:revision},200));
        const exchange=bytes=>fetch(base+'/station/setup/exchange',{method:'POST',headers:{'X-Station-Setup':bytes.subarray(-64).toString()}});
        await expect(other,settingsRoute+'/deployment',{deployRevision:revision,mode:'managed',gamePort:9901},403);
        await expect(owner,settingsRoute+'/deployment',{deployRevision:revision,mode:'bad',gamePort:9901},400);
        await save('mcsm');
        const stale=await issue();
        await save('platform');
        assert.equal((await exchange(stale)).status,409);
        assert.equal((await expect(owner,credential,undefined,200)).revision,current.revision);
        console.log('PASS: deployment choices persist, preserve active credentials, and invalidate outdated installers.');
    }
    const rotated=await expect(owner,credential,{action:'rotate',revision:current.revision},200);
    await expect(owner,credential,{action:'revoke',revision:current.revision},409);
    const eachToken=async token=>(await fetch(base+'/node/'+serverId+'/policy',{headers:{Authorization:'Bearer '+token}})).status;
    assert.equal(await eachToken(enrollment.nodeToken),401);
    assert.equal(await eachToken(rotated.nodeToken),200);
    await expect(owner,credential,{action:'revoke',revision:rotated.credential.revision},200);
    assert.equal(await eachToken(rotated.nodeToken),401);
    const lastRevision=(await expect(owner,credential,undefined,200)).revision;
    const reissued=Buffer.from(await expect(owner,'/workspace/admin/package',{serverId,reissue:true,revision:lastRevision},200));
    assert.ok(reissued.includes('secrets/server.token')&&reissued.includes('server.json'));
    assert.equal((await expect(owner,credential,undefined,200)).revision,lastRevision+1);
    console.log('PASS: files-only download, owner scope, revision conflicts, atomic package reissue.');
    for(const mode of ['platform','mcsm','managed']){
        const before=await expect(owner,credential,undefined,200);
        const {revision:deployRevision}=await expect(owner,'/workspace/admin/server/'+serverId+'/deployment',
            {mode,deployRevision:before.deploy_revision,gamePort:9901},200);
        const request={serverId,credentialsOnly:true,reissue:true,revision:before.revision,deployRevision};
        await expect(other,'/workspace/admin/package',request,403);
        await expect(owner,'/workspace/admin/package',{...request,deployRevision:deployRevision+1},409);
        const file=Buffer.from(await expect(owner,'/workspace/admin/package',request,200));
        assert.equal(file.includes('Station/direct.txt'),mode==='mcsm');
        assert.equal(file.includes('Station/secrets/server.token'),mode!=='mcsm');
        assert.ok(!file.includes('Station.Node.exe')&&!file.includes('Station.Game.Classified.dll')&&!file.includes('server.json'));
        await expect(owner,'/workspace/admin/package',request,409);
        assert.equal((await expect(owner,credential,undefined,200)).revision,before.revision+1);
    }
    console.log('PASS: managed, platform and direct credential only downloads, tenant and stale revision checks.');
    if(process.env.STATION_SETUP_TEST){
        const route='/workspace/admin/server/'+serverId;
        const url=base+'/station/setup/exchange';
        for(const mode of ['platform','mcsm','managed']){
            const row=(await expect(owner,'/workspace/admin/overview',undefined,200)).servers.find(r=>r.id===serverId);
            const {revision}=await expect(owner,route+'/deployment',{mode,deployRevision:row.deploy_revision,gamePort:9901},200);
            const installer=Buffer.from(await expect(owner,route+'/installer',{deployRevision:revision},200));
            assert.ok(installer.subarray(0,-111).equals(await readFile(process.env.STATION_SETUP_TEST)));
            const headers={'X-Station-Setup':installer.subarray(-64).toString()};
            const temp=await mkdtemp(join(tmpdir(),'station-setup-check-'));
            await writeFile(join(temp,'installer.exe'),installer);
            await mkdir(join(temp,'SCP Classified Site_Data'));
            await writeFile(join(temp,'SCP Classified Site.exe'),'fixture');
            const pin=new X509Certificate(await readFile(process.env.NODE_EXTRA_CA_CERTS)).fingerprint256.replaceAll(':','');
            const runner=join(dirname(process.env.STATION_SETUP_TEST),'..','InstallerCheck.exe');
            execFileSync(runner,[base,mode,serverId,pin],{cwd:temp,windowsHide:true,stdio:'pipe'});
            const zip=await readFile(join(temp,'install.zip'));
            assert.equal((await fetch(url,{method:'POST',headers})).status,410);
            assert.equal(zip.includes('Station/Station.Node.exe'),mode!=='mcsm');
            assert.ok(zip.includes('启动与目录说明.txt'));
            assert.equal((await readFile(join(temp,'Station','mode.txt'),'utf8')).trim(),mode);
            const token=(await readFile(join(temp,'Station',mode==='mcsm'?'direct.txt':'secrets/server.token'),'utf8')).trim().split('\n').at(-1);
            assert.equal(await eachToken(token),200);
        }
        console.log('PASS: each installer exchanges once, installs in a clean game fixture and binds to this test server.');
    }
    console.log('PASS: atomic acknowledgment, granular governance, scoped audit, session management and node credential lifecycle.');
    }
}finally{await new Promise(resolve=>listener.close(resolve));}

async function nativeSessions(entry,login,token){
 const browser=client(), app=client(), renew='/workspace/admin/native-renew';
 const email=login.email;
 async function proof(purpose){
    const verifier=createHash('sha256').update(randomUUID()).digest('hex').toUpperCase();
    const challenge=createHash('sha256').update(verifier).digest('hex').toUpperCase();
    await expect(browser,'/workspace/native/proof',{challenge,purpose,capToken:token()},204);
    return verifier;
 }
 const v=await expect(browser,'/workspace/send-code',{...entry,verifier:await proof('sendCode')},202);
 await expect(browser,'/workspace/signup',{...login,challenge:v.challenge,name:'Native test',code:mail.get(email),verifier:await proof('signup')},200);
 await expect(app,'/workspace/native/login',{...login,verifier:await proof('recoverySend')},400);
 await expect(browser,renew,{},401);
 const bundled=client();
 await expect(bundled,"/workspace/client-login",{...login,remember:true},400);
 await expect(bundled,"/workspace/client-login",{...login,remember:true,capToken:token()},200);
 await expect(bundled,renew,{},200);
 await expect(bundled,"/workspace/logout",{},204);
 await expect(bundled,renew,{},401);
 async function start(who,remember){
    const verifier=createHash('sha256').update(randomUUID()).digest('hex').toUpperCase();
    const challenge=createHash('sha256').update(verifier).digest('hex').toUpperCase();
    const data={...login,remember,verifier};
    await expect(who,'/workspace/native/login',data,400);
    await expect(browser,'/workspace/native/proof',{challenge,capToken:token()},204);
    assert.equal((await expect(who,'/workspace/native/status',{verifier},200)).ready,true);
    await expect(who,'/workspace/native/login',data,200);
    await expect(client(),'/workspace/native/login',data,400);
 }
 await start(app,true);
 const a=await expect(app,renew,{},200);
 assert.ok(Math.abs(Date.parse(a.expires)-Date.now()-30*86400000)<5000);
 const list=await expect(browser,'/workspace/admin/sessions',undefined,200);
 const other=list.find(x=>!x.current);
 assert.ok(Date.parse(other.expires)>Date.parse(list.find(x=>x.current).expires));
 await expect(browser,'/workspace/admin/sessions/'+other.session_id+'/revoke',{},204);
 await expect(app,renew,{},401);
 const short=client();await start(short,false);await expect(short,renew,{},401);
 await start(app,true);await expect(app,'/workspace/logout',{},204);await expect(app,renew,{},401);
 await start(app,true);
 await expect(browser,'/workspace/recovery/send',{...entry,verifier:await proof('recoverySend')},202);
 await expect(browser,'/workspace/recovery/reset',{email,password:'Native-test99',token:mail.get(email),verifier:await proof('recoveryReset')},200);
 await expect(app,renew,{},401);
 console.log('PASS native proof, replay, 30 days, browser isolation, opt-out, revoke, logout, password reset');
}
