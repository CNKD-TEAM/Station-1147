// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
import assert from 'node:assert/strict';
import {createHash,randomUUID} from 'node:crypto';

export async function testMarket({base,owner,other,member,groupId,serverId,expect,nodeToken}){
 const market='/workspace/admin/market', voice='/workspace/admin/voice', server=serverId;
 const control=(action,extra={})=>({action,plugin:'voice',server,...extra});
 const node=base+'/node/'+serverId+'/';
 const hash=(await expect(owner,market,undefined,200)).binaryHash;
 const agent=async (extra={})=>{
    const res=await fetch(node+'market',{method:'POST',headers:{Authorization:'Bearer '+nodeToken,'Content-Type':'application/json'},body:JSON.stringify({build:'1.0.0',hash,writable:true,present:false,...extra})});
    assert.equal(res.status,200);return res.text();
 };
 const list=async()=>(await expect(owner,market,undefined,200)).servers.find(x=>x.id===server);
 assert.equal((await list()).automatic,false);
 await expect(other,market,control('install'),403);
 await expect(owner,market,control('install'),409);
 const zip=await expect(owner,market,control('download'),200);
 assert.ok(Buffer.from(zip).includes(Buffer.from('Plugins/Station.Voice.Classified.dll')));
 assert.equal(await agent({hash:'mismatch'}),'idle');
 assert.equal((await list()).automatic,false);
 assert.equal(await agent(),'idle');
 await expect(owner,market,control('install'),200);
 await expect(owner,market,control('install'),409);
 const [op,receipt,,sid,key]=(await agent()).split('|');
 assert.equal(op,'install');assert.equal(server,sid);assert.equal(key.length,64);
 await agent({ok:true,present:true,receipt});
 assert.equal((await list()).result,'written');
 const blank='00000000-0000-0000-0000-000000000000';
 const pull=(cursor=blank+'|0|1|0',secret=key)=>fetch(node+'voice',{method:'POST',headers:{Authorization:'Bearer '+secret,'Content-Type':'text/plain'},body:cursor});
 assert.equal((await pull(undefined,nodeToken)).status,401);
 assert.equal(await (await pull(blank+'|0|0|0')).text(),'idle');
 const model=await expect(owner,market,undefined,200);
 for(const platform of ['android','windows','web']){
    const page=await expect(owner,market+'/voice/'+server+'/'+platform,undefined,200);
    assert.equal(JSON.parse(page.raw).platform,platform);
    assert.equal(createHash('sha256').update(page.raw).digest('hex').toUpperCase(),model.hashes[platform]);
    assert.ok(page.grants.includes('file'));
 }
 await expect(owner,market,control('grant',{group:randomUUID(),permissions:['view','unsupported']}),400);
 await expect(owner,market,control('grant',{group:randomUUID(),permissions:['view']}),403);
 assert.equal((await expect(member,market,undefined,200)).servers.length,0);
 await expect(member,market,control('download'),403);
 await expect(member,market,control('grant',{group:groupId,permissions:['view']}),403);
 await expect(owner,market,control('grant',{group:groupId,permissions:['view']}),200);
 const readOnly=await expect(member,market+'/voice/'+server+'/android',undefined,200);
 assert.deepEqual(readOnly.grants,['view']);
 assert.equal(readOnly.groups.length,0);
 await expect(member,voice,{action:'status',server},200);
 await expect(member,voice,{action:'start',server,mode:'live'},403);
 await expect(owner,market,control('grant',{group:groupId,permissions:['view','file']}),200);
 const wav=Buffer.alloc(16044);
 wav.write('RIFF');wav.writeUInt32LE(16036,4);wav.write('WAVEfmt ',8);wav.writeUInt32LE(16,16);
 wav.writeUInt16LE(1,20);wav.writeUInt16LE(1,22);wav.writeUInt32LE(8000,24);wav.writeUInt32LE(16000,28);
 wav.writeUInt16LE(2,32);wav.writeUInt16LE(16,34);wav.write('data',36);wav.writeUInt32LE(16000,40);
 const prepared=await expect(owner,voice,{server,action:'prepare',mode:'file',data:wav.toString('base64')},200);
 assert.equal(Buffer.from(prepared.data,'base64').length,16000);
 await new Promise(resolve=>setTimeout(resolve,1050));
 await expect(owner,voice,{server,action:'prepare',mode:'file',data:'AAAA'},400);
 const start={server,action:'start',mode:'file',data:prepared.data};
 await expect(owner,voice,start,409);
 await pull();
 await expect(owner,voice,{...start,servers:[randomUUID()]},403);
 const {job}=await expect(member,voice,start,200);
 await expect(member,voice,{server,action:'stop',job},403);
 await expect(owner,market,control('grant',{group:groupId,permissions:[]}),200);
 await expect(member,voice,{action:'status',server},403);
 await expect(owner,voice,start,409);
 const packet=(await (await pull()).text()).split('|');
 assert.equal(packet[0],job);assert.equal(packet[1],'0');assert.equal(Buffer.from(packet[2],'base64').length,4000);
 assert.ok((await (await pull(job+'|4000|1|1')).text()).startsWith(job+'|4000|'));
 const status=await expect(owner,voice,{server,action:'status'},200);
 assert.equal(status.rows[0].started,1);
 await expect(owner,voice,{server,action:'stop',job},200);
 assert.equal(await (await pull(job+'|8000|1|1')).text(),'stop');
 const live=await expect(owner,voice,{server,action:'start',mode:'live'},200);
 const frame={action:'chunk',job:live.job,server,offset:0,data:prepared.data};
 await expect(owner,voice,frame,200);await expect(owner,voice,frame,409);
 await expect(owner,voice,{action:'finish',server,job:live.job},200);
 await expect(owner,market,control('uninstall'),200);
 const del=(await agent({present:true})).split('|');
 assert.equal(del[0],'uninstall');await agent({receipt:del[1],ok:true});
 assert.equal((await list()).installed,false);
 assert.equal((await pull()).status,401);
 await expect(owner,market+'/voice/'+server+'/web',undefined,403);
 console.log('PASS: plugin market, fallback archive, node receipts, grants, 3 UI downloads, PCM, streaming, scoped stop and uninstall.');
}
