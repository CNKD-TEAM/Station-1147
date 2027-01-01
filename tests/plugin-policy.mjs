// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import {strict as assert} from 'node:assert'
import {randomUUID,createHash} from 'node:crypto'
import {spawn} from 'node:child_process'
import {join} from 'node:path'
import {mkdir,writeFile,readFile} from 'node:fs/promises'
import {setTimeout as wait} from 'node:timers/promises'
export async function verifyPolicy({base,owner,admin,foreign,expect}){
  assert.match(base,/^http:\/\/127\.0\.0\.1:\d+$/)
  const fleet='/workspace/admin/v2/fleet'
  const list=()=>expect(admin,fleet,undefined,200)
  const {actor,plugin}=await list()
  const ownerRows=()=>expect(owner,fleet,undefined,200)
  const user=(await ownerRows()).actor
  const outside=(await expect(foreign,fleet,undefined,200)).actor
  assert.equal(plugin.latest,'0.9.7')
  const push=async(action,args={},code=200)=>expect(admin,fleet+'/plugin-policy',{actor,action,digest:plugin.digest,revision:(await list()).plugin.revision,...args},code)
  const server=async(name,mode='platform')=>{
    const id=randomUUID()
    const {nodeToken}=await expect(owner,'/workspace/admin/server',{name,game:'classified',serverId:id},201)
    const url=base+'/node/'+id+'/'
    const headers={Authorization:'Bearer '+nodeToken,'Content-Type':'application/json','X-Station-Process-Owner':mode}
    let boot=randomUUID(),tick=0
    const live=async (version,restart=false)=>{
      if(restart)boot=randomUUID()
      const policy=await fetch(url+'policy',{headers})
      assert.equal(policy.status,200)
      const digest=createHash('sha256').update(await policy.text()).digest('hex').toUpperCase()
      const telemetry='station-live-v1\t'+(++tick)+'\t'+Math.floor(Date.now()/1000)+'\t0\t'+version+'\nS\tround\twaiting\n'
      const ack=await fetch(url+'ack',{headers,method:'POST',body:JSON.stringify({boot,digest,telemetry})})
      assert.equal(ack.status,204)
    }
    return {id,live,nodeToken,read:async()=>(await list()).rows.find(s=>s.id===id)}
  }
  const a=await server('更新接口甲'),b=await server('更新接口乙','managed'),high=await server('高版本')
  await a.live('0.9.4');await b.live('0.9.5');await high.live('0.10.0')
  const direct=(await ownerRows()).rows.find(r=>r.id===a.id)
  assert.equal(direct.offer.ready,false)
  assert.equal((await ownerRows()).rows.find(r=>r.id===high.id).offer,null)
  await expect(owner,fleet+'/'+a.id+'/plugin-update',{actor:user},409)
  await expect(owner,fleet+'/plugin-policy',{actor,action:'all',revision:0},403)
  await push('minimum',{minimum:'0.9.8'},400)
  await push('minimum',{minimum:'9.x'},400)
  await push('single',{server:a.id,digest:'A'.repeat(64)},409)
  await push('single',{server:a.id},409)
  await push('single',{server:b.id})
  assert.equal((await a.read()).plugin_target,null)
  assert.equal((await b.read()).plugin_target,'0.9.7')
  await push('all',{revision:plugin.revision},409)
  await push('all',{},409)
  assert.equal((await b.read()).plugin_target,'0.9.7')
  assert.equal((await high.read()).plugin_target,null)
  assert.equal((await a.read()).plugin_target,null)
  assert.equal((await b.read()).plugin_verified,null)
  await b.live('0.9.7',true)
  assert.ok((await b.read()).plugin_verified)
  await push('all',{pilot:b.id})
  await a.live('0.9.7')
  await push('minimum',{minimum:'0.9.6'})
  const old=await server('新接入旧版')
  await old.live('0.9.5')
  assert.equal((await old.read()).plugin_target,'0.9.7')
  await push('minimum',{minimum:''})
  assert.equal((await old.read()).plugin_target,null)
  const bound=await a.read()
  await expect(owner,'/workspace/admin/nodes/'+a.id+'/credential',{action:'rotate',revision:bound.credential_revision},200)
  const rebound=await a.read()
  assert.equal(rebound.plugin_verified,null)
  assert.equal(rebound.plugin_version,null)
  console.log('PASS: platform-only actions, single versus all targets, stale policy and digest, no downgrade, minimum on new connection, fresh acknowledgment and disable.')
  const node=await server('实机更新测试','managed')
  await node.live('0.9.5')
  const dir=join(process.env.STATION_DESK_ROOT,'policy')
  const files=process.env.Workspace__DeploymentDirectory
  await mkdir(join(dir,'Plugins'),{recursive:true})
  await mkdir(join(dir,'SCP Classified Site_Data'),{recursive:true})
  await writeFile(join(dir,'SCP Classified Site.exe'),await readFile(join(process.env.STATION_DESK_ROOT,'SCP Classified Site.exe')))
  await writeFile(join(dir,'key.txt'),node.nodeToken)
  const dll='Station.Game.Classified.dll',target=join(dir,'Plugins',dll)
  await writeFile(target,'old fixture')
  await writeFile(join(dir,'server.json'),JSON.stringify({ServerId:node.id,GameRoot:'.',Center:base,GamePort:25001,Mode:'managed',CacheRoot:'cache',NodeTokenFile:'key.txt',AllowForceStop:true,ReleasePublicCert:join(files,'release.cer')}))
  const worker=spawn(process.env.STATION_TEST_NODE,['run-profile',join(dir,'server.json')],{windowsHide:true,stdio:['ignore','ignore','inherit']})
  try{
    for(let i=0;i<18&&!(await node.read()).updater_seen;i++)await wait(800)
    assert.ok((await node.read()).updater_seen)
    const op=async(action,row)=>expect(admin,fleet+'/'+node.id,{actor,action,session:row.game_session,requestId:randomUUID(),revision:row.revision},200)
    async function until(predicate){
      for(let i=0;i<50;i++){
        const state=await node.read()
        if(predicate(state))return state
        if(state.plugin_job==='waiting_stop')await node.live('0.9.5')
        await wait(850)
      }
      throw Error('Timed out waiting for supervised process or rollout report')
    }
    await op('start',await until(s=>s.process_status==='stopped'))
    const before=await until(s=>s.game_session&&s.process_status==='running')
    await node.live('0.9.5')
    const state=async()=>(await ownerRows()).rows.find(r=>r.id===node.id)
    const info=await state()
    assert.ok(info.offer?.ready)
    const url=fleet+'/'+node.id+'/plugin-update'
    const change={actor:user,digest:plugin.digest,current:info.plugin_version,revision:info.revision,credential:info.credential_revision}
    await expect(foreign,url,{...change,actor:outside},403)
    await expect(owner,url,{...change,revision:info.revision+1},409)
    await expect(owner,url,{...change,digest:'0'.repeat(64)},409)
    assert.equal((await expect(owner,url,change,200)).target,'0.9.7')
    await expect(owner,url,change,409)
    assert.equal((await state()).offer.ready,false)
    assert.equal((await state()).plugin_source,'owner')
    console.log('PASS: managed owner-only update, direct mode unavailable, foreign workspace denied, stale digest and revision rejected, duplicate suppressed.')
    await until(s=>s.plugin_job==='waiting_stop')
    assert.equal(await readFile(target,'utf8'),'old fixture')
    const after=await until(s=>s.plugin_job==='installed'&&s.process_status==='running'&&s.game_session&&s.game_session!==before.game_session)
    assert.equal(after.desired_process,'running')
    assert.equal((await node.read()).plugin_job,'installed')
    assert.equal((await node.read()).plugin_verified,null)
    assert.deepEqual(await readFile(target),await readFile(join(files,dll)))
    assert.equal(await readFile(join(dir,'Station','Backups',dll+'.previous'),'utf8'),'old fixture')
    await node.live('0.9.7')
    assert.ok((await node.read()).plugin_verified)
    assert.equal((await state()).offer,null)
    await op('terminate',await node.read())
    await until(s=>s.process_status==='stopped')
    await push('minimum',{minimum:''})
    console.log('PASS: real Station.Node validated signed catalog, stopped running fixture, backed up previous file, installed exact DLL, restarted fixture and awaited separate game report.')
  }finally{worker.kill()}
}
