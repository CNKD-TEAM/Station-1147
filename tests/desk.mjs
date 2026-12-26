// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import http from 'node:http'
import assert from 'node:assert/strict'
import {randomUUID} from 'node:crypto'
import {spawn} from 'node:child_process'
import {join} from 'node:path'
import {mkdir,writeFile,readFile} from 'node:fs/promises'
import {setTimeout as wait} from 'node:timers/promises'

export async function verifyDesk({base,owner,other,expect}){
  assert.match(base,/^http:\/\/127\.0\.0\.1:\d+$/)
  const fleet='/workspace/admin/v2/fleet'
  const actor=(await expect(owner,fleet,undefined,200)).actor
  const make=(serverId,name)=>expect(owner,'/workspace/admin/server',{serverId,name,game:'classified'},201)
  const controller=id=>async(action,data={},code=200)=>expect(owner,fleet+'/'+id+'/desk',{actor,action,...data},code)
  const cloud=process.env.STATION_TEST_PANEL
  await make(cloud,'固定游戏测试')
  let running=false,autoStart=false,file='测试内容'
  const panel=http.createServer(async(req,res)=>{
    let url=new URL(req.url,'http://localhost')
    assert.equal(url.searchParams.get('uuid'),'a'.repeat(32))
    assert.equal(url.searchParams.get('daemonId'),'b'.repeat(32))
    assert.equal(url.searchParams.get('apikey'),'local-test')
    let body='';for await(const b of req)body+=b
    let data=true
    switch(url.pathname){
      case '/api/instance':data={instanceUuid:'a'.repeat(32),started:1,status:running?3:0,config:{eventTask:{autoStart,autoRestart:true,autoRestartMaxTimes:3}},processInfo:{pid:running?987:0}};break
      case '/api/protected_instance/open':running=true;break
      case '/api/protected_instance/kill':case '/api/protected_instance/stop':running=false;break
      case '/api/protected_instance/instance_update':{
        const policy=JSON.parse(body).eventTask;assert.equal(policy.autoRestart,true);assert.equal(policy.autoRestartMaxTimes,3);autoStart=policy.autoStart;break
      }
      case '/api/files/list':assert.equal(url.searchParams.get('target'),'/');data={total:2,items:[{type:0,name:'Station',size:0},{type:1,name:'test.txt',size:2}]};break
      case '/api/files/':{const parsed=JSON.parse(body);assert.equal(parsed.target,'/test.txt');if(parsed.text)file=parsed.text;else data=file;break}
      default:assert.fail('unexpected route')
    }
    res.setHeader('Content-Type','application/json');res.end(JSON.stringify({status:200,data}))
  })
  await new Promise(resolve=>panel.listen(25176,'127.0.0.1',resolve))
  try{
    const call=controller(cloud)
    const foreign=(await expect(other,fleet,undefined,200)).actor
    await expect(other,fleet+'/'+cloud+'/desk',{action:'info',actor:foreign},403)
    const state=await call('info')
    await call('open',{stamp:state.stamp})
    await call('kill',{stamp:state.stamp},409)
    for(const cmd of ['autoOn','stop','open','kill'])await call(cmd,{stamp:(await call('info')).stamp})
    assert.ok(autoStart&&!running)
    assert.equal((await call('list')).items.length,1)
    const path='test.txt', read=await call('read',{path})
    await call('save',{path,hash:read.hash,text:'新内容'})
    await call('save',{path,hash:read.hash,text:'旧内容'},409)
    assert.equal(file,'新内容')
    console.log('PASS: simulated MCSM binding, foreign workspace denied, start/stop/kill, boot setting, root listing and stale save.')
  }finally{panel.close()}
  const id=randomUUID(), {nodeToken}=await make(id,'独立节点测试')
  const dir=process.env.STATION_DESK_ROOT
  await mkdir(join(dir,'Plugins'),{recursive:true})
  await mkdir(join(dir,'SCP Classified Site_Data'),{recursive:true})
  await writeFile(join(dir,'key.txt'),nodeToken)
  await writeFile(join(dir,'test.txt'),'测试数据')
  await writeFile(join(dir,'server.json'),JSON.stringify({ServerId:id,GameRoot:'.',Center:base,GamePort:25000,Mode:'managed',CacheRoot:'cache',NodeTokenFile:'key.txt'}))
  const worker=spawn(process.env.STATION_TEST_NODE,['run-profile',join(dir,'server.json')],{windowsHide:true,stdio:['ignore','ignore','inherit']})
  const state=async()=>(await expect(owner,fleet,undefined,200)).rows.find(s=>s.id===id)
  async function until(check){
    for(let i=0;i<25;i++){const s=await state();if(check(s))return s;await wait(800)}
    throw Error('No managed game receipt')
  }
  try{
    const call=controller(id)
    const stopped=await until(s=>s.host_boot&&s.process_status==='stopped')
    assert.ok((await call('list')).items.some(x=>x.name==='test.txt'))
    const path='test.txt', {hash}=await call('read',{path})
    await call('save',{path,hash,text:'新的数据'})
    assert.equal(await readFile(join(dir,path),'utf8'),'新的数据')
    await call('save',{path,hash,text:'旧内容'},409)
    const op=(row,action)=>expect(owner,fleet+'/'+id,{actor,action,session:row.game_session,requestId:randomUUID(),revision:row.revision},200)
    await op(stopped,'start')
    const active=await until(s=>s.process_status==='running'&&s.game_session)
    await op(active,'terminate')
    await until(s=>s.process_status==='stopped'&&s.desired_process==='stopped')
    await wait(3500)
    assert.equal((await state()).process_status,'stopped')
    console.log('PASS: real node profile, Windows boot registration, root listing, edit conflict and scoped game fixture termination with no restart.')
  }finally{worker.kill()}
}
