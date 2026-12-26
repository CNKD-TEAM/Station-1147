// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import { createServer } from 'node:http'
import { spawn } from 'node:child_process'
import { mkdir, readFile, writeFile, copyFile, mkdtemp } from 'node:fs/promises'
import { join, resolve } from 'node:path'
import { randomUUID,randomBytes } from 'node:crypto'
import { setTimeout as delay } from 'node:timers/promises'
import assert from 'node:assert/strict'

const [fixture,release,work,version]=process.argv.slice(2)
const bytes=await readFile(join(release,'Station.Node.exe'))
const signature=await readFile(join(release,'Station.Node.exe.sig'),'utf8')
async function run(mode){
  const dir=await mkdtemp(join(resolve(work),'update-'+mode+'-'))
  const id=randomUUID(),job=randomUUID().replaceAll('-','')
  const binary=join(dir,'Station.Node.exe')
  const token=randomBytes(32).toString('hex')
  await mkdir(join(dir,'SCP Classified Site_Data'))
  await mkdir(join(dir,'Plugins'))
  await copyFile(fixture,binary)
  await copyFile(join(release,'release.cer'),join(dir,'release.cer'))
  await writeFile(join(dir,'SCP Classified Site.exe'),'test fixture')
  await writeFile(join(dir,'server.token'),token)
  let done=false,offered=false,stopped=false,requests=0,trial=false,log=''
  const server=createServer((req,res)=>{
    req.resume()
    const h=req.headers
    if(h.authorization!=='Bearer '+token){res.writeHead(401);return res.end()}
    if(req.url.endsWith('/process')&&req.method==='GET')return res.end(JSON.stringify({revision:1,desired:'stopped'}))
    if(req.url.endsWith('/process'))stopped=true
    if(!req.url.endsWith('/policy')){res.writeHead(204);return res.end()}
    requests++
    const current=h['x-station-node-version']
    if(h['x-station-node-download']===job){
      res.setHeader('X-Station-Node-Signature',signature.trim())
      return res.end(mode==='invalid'?bytes.subarray(0,bytes.length-1):bytes)
    }
    if(current===version){
      if(h['x-station-node-trial']){
        trial=true
        if(mode==='rollback'){res.writeHead(503);return res.end()}
      }else if(mode==='success'&&trial)done=true
    }else if(h['x-station-node-result']===job+'.'+(mode==='rollback'?'rollback':'failed'))done=true
    else if(stopped&&!offered&&h['x-station-node-updater']==='1'){
      offered=true
      res.setHeader('X-Station-Node-Job',job)
      res.setHeader('X-Station-Node-Target',version)
    }
    res.end('station-policy-v1\n')
  })
  await new Promise(r=>server.listen(0,'127.0.0.1',r))
  await writeFile(join(dir,'server.json'),JSON.stringify({ServerId:id,Center:'http://127.0.0.1:'+server.address().port,
    GameRoot:'.',NodeTokenFile:'server.token',CacheRoot:'cache',GamePort:5341,Mode:'managed',ReleasePublicCert:'release.cer'}))
  const child=spawn(binary,['run-profile','server.json'],{cwd:dir,windowsHide:true})
  for(const stream of [child.stdout,child.stderr])stream.on('data',chunk=>{log+=chunk.toString()})
  try{
    for(let i=0;i<95&&!done&&child.exitCode===null;i++)await delay(1000)
    assert.ok(done&&offered&&trial===(mode!=='invalid'),mode+' requests '+requests+' '+log.slice(-800))
    assert.equal(await readFile(join(dir,'server.token'),'utf8'),token)
    console.log('PASS: '+mode+', signed worker trial='+trial+', policy requests='+requests)
  }finally{
    child.stdin.end('stop\n')
    server.close()
    server.closeAllConnections()
  }
}
await Promise.all(['success','invalid','rollback'].map(run))
