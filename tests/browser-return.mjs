// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Offline browser page contract. Only local DOM events and center responses are used.
import assert from 'node:assert/strict'
import {readFile} from 'node:fs/promises'
import {runInNewContext} from 'node:vm'
import {setImmediate as settle} from 'node:timers/promises'
const asset=name=>readFile(new URL('../src/Station.Center/wwwroot/native-verify.'+name,import.meta.url),'utf8')
const source=await asset('js'), html=await asset('html')
const uri=html.match(/id="returnApp" href="([^"]+)" hidden/)[1]
assert.equal(uri,'station1147://verification/return')
async function load(search,ok,blocked=false){
  const opened=[],requests=[],events={},nodes={}
  for(const id of html.matchAll(/id="(\w+)"/g))nodes[id[1]]={}
  nodes.returnApp={href:uri,hidden:true}
  nodes.widget={append(){},replaceChildren(){}}
  const challenge='A'.repeat(64)
  const location={search,hash:'#'+challenge,pathname:'/native-verify.html',assign(link){
    assert.equal(nodes.returnApp.hidden,false)
    opened.push(link)
    if(blocked)throw new Error('external navigation blocked')
  }}
  const document={getElementById:id=>nodes[id],createElement:()=>({
    setAttribute(){},addEventListener:(name,cb)=>{events[name]=cb}
  })}
  await runInNewContext(source,{document,URLSearchParams,location,customElements:{get:()=>true},
    history:{replaceState:(_,title,url)=>{assert.equal(url,location.pathname);location.hash=''}},
    fetch:async(url,options)=>{
      assert.equal(options.credentials,'omit')
      if(url==='/workspace/site-profile')return {ok:true,json:async()=>({captcha:{ready:true}})}
      assert.equal(url,'/workspace/native/proof')
      assert.deepEqual(opened,[])
      assert.equal(nodes.returnApp.hidden,true)
      requests.push(JSON.parse(options.body))
      return {ok}
    }
  })
  assert.equal(nodes.returnApp.hidden,true)
  assert.deepEqual(opened,[])
  if(events.solve){
    const event={detail:{token:'local-test'}}
    await Promise.all([events.solve(event),events.solve(event)])
    await settle()
    assert.equal(requests.length,1)
    assert.equal(requests[0].challenge,challenge)
  }
  return {opened,nodes,requests,location}
}
const android='?app=android&purpose=login&returnUrl=https://example.invalid'
for(const purpose of ['login','signup','sendCode','recoverySend','recoveryReset']){
  const result=await load(android.replace('login',purpose),true)
  assert.equal(result.requests[0].purpose,purpose)
  assert.deepEqual(result.opened,[uri])
  assert.equal(result.location.hash,'')
  assert.equal(result.nodes.returnApp.hidden,false)
}
const denied=await load(android,true,true)
assert.deepEqual(denied.opened,[uri])
assert.equal(denied.nodes.returnApp.hidden,false)
assert.match(denied.nodes.state.textContent,/手动切回/)
for(const [query,ok] of [['',true],['?app=windows',true],[android,false],['?app=android&purpose=unknown',true]]){
  const result=await load(query,ok)
  assert.equal(result.nodes.returnApp.hidden,true)
  assert.deepEqual(result.opened,[])
}
console.log('PASS five verification purposes, confirmed-only fixed return, manual fallback, legacy, duplicate events and errors')
