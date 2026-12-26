// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import {createServer} from 'node:http'
import {readFile} from 'node:fs/promises'
import {execFile} from 'node:child_process'
import {promisify} from 'node:util'
import {join,resolve} from 'node:path'
import {randomUUID} from 'node:crypto'
import assert from 'node:assert/strict'
const [web,edge,scratch]=process.argv.slice(2)
const actor=randomUUID(), id=randomUUID(), session=randomUUID(), boot=randomUUID()
const snapshot={actor,scope:id,role:'owner',name:'服主',workspace:'测试服',permissions:['ban.issue','member.override','live.read'],servers:[
  {id,boot,connected:true,seen:new Date().toISOString(),ttl:30,name:'测试服',players:[{uid:'12345',nickname:'联调',session,isProtected:true}]}]}
const probe=String.raw`
let tries=0;
const timer=setInterval(async()=>{
  if(++tries>80)clearInterval(timer);
  const btn=[...document.querySelectorAll('button')].find(b=>b.textContent.trim()==='封禁');
  if(!btn||btn.disabled)return;
  clearInterval(timer);
  try{
    btn.click()
    const tick=()=>new Promise(r=>setTimeout(r,40))
    for(let i=0;i<30&&!document.querySelector('.duration-picks button');i++)await tick()
    const box=document.querySelector('#actionDuration'),input=box.querySelector('input'),bar=box.querySelector('[type=range]')
    const result=[input.type,box.querySelector('small').innerText.includes('1d30h'),box.querySelector('select')===null]
    const sel=document.querySelector('dialog select')
    sel.selectedIndex=1;sel.dispatchEvent(new Event('change'));await tick()
    result.push(bar.min,bar.max)
    bar.value=5400;bar.dispatchEvent(new Event('input'));result.push(input.value)
    box.querySelector('.duration-picks button').click();result.push(input.value)
    input.value='1d30';input.dispatchEvent(new Event('input'));result.push(input.checkValidity())
    input.value='1d30h';input.dispatchEvent(new Event('input'));result.push(input.checkValidity())
    const dialog=document.querySelector('dialog')
    result.push(box.querySelector('output').textContent.includes('54 小时'),dialog.scrollWidth<=dialog.clientWidth+1)
    document.querySelector('dialog button[type=submit]').click()
    await tick()
    document.title=JSON.stringify(result)
  }catch(e){document.title=e.message}
},40)`
const submissions=[]
const server=createServer(async(req,res)=>{
  const p=new URL(req.url,'http://localhost').pathname
  if(p==='/workspace/admin/v2/live')return res.end(JSON.stringify(snapshot))
  if(p==='/api/servers/'+id+'/durations')return res.end(JSON.stringify([{duration_presets:['45m','2h']}]))
  if(p==='/api/servers/'+id+'/templates')return res.end(JSON.stringify([{tag:'堵电梯(30min-2h)',body:'禁止堵电梯',id:randomUUID(),version:1,kind:'ban'}]))
  if(p==='/api/servers/'+id+'/penalties'){
    let body='';for await(const part of req)body+=part
    submissions.push(JSON.parse(body));return res.end('{}')
  }
  if(!/^\/(v2\/(assets\/[\w.-]+|index.html)|[\w.-]+\.(js|css))$/.test(p)){res.writeHead(404);return res.end()}
  try{
    const content=await readFile(join(web,p),'utf8')
    res.setHeader('Content-Type',(p.endsWith('.js')?'text/javascript':p.endsWith('.css')?'text/css':'text/html')+'; charset=utf-8')
    res.end(p.endsWith('.html')?content.replace('</body>','<script>'+probe+'</script></body>'):content)
  }catch{res.writeHead(404);res.end()}
})
await new Promise(r=>server.listen(0,'127.0.0.1',r))
try{
  for(const size of ['390,844','1280,820']){
    const {stdout}=await promisify(execFile)(edge,['--headless=new','--no-first-run','--disable-gpu','--disable-extensions','--window-size='+size,'--user-data-dir='+resolve(scratch,randomUUID()),'--virtual-time-budget=4500','--dump-dom','http://127.0.0.1:'+server.address().port+'/v2/index.html'],{windowsHide:true,timeout:30000})
    const title=stdout.match(/<title>(.*?)<\/title>/)?.[1]
    console.log(size,title)
    assert.deepEqual(JSON.parse(title),['text',true,true,'1800','7200','1h30m','45m',false,true,true,true])
    const body=submissions.pop()
    assert.equal(body.duration,'1d30h');assert.equal(body.session,session)
    assert.equal(body.original,'禁止堵电梯');assert.equal(body.expires,undefined)
  }
}finally{server.close()}
