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
const phases=['waiting','started','unavailable','silent','stopped']
const labels=['已就绪 · 等待开局','回合进行中','游戏未就绪','外部托管','已停止']
const rows=phases.map((phase,i)=>({
  id:randomUUID(),name:phase,game_kind:'classified',ever_connected:true,connected:true,
  process_status:i===4?'stopped':'running',recent:true,
  plugin_online:i!==3,round_state:i===4?'waiting':phase,duty:'owner',plugin_version:'0.9.7',
  deploy_port:i===1?5341:null,node_version:[null,'5.18.4','5.18.3',null,'5.18.3'][i],
  node_updater:i===2||i===4,deploy_mode:i===3?'mcsm':'managed',desired_process:i===4?'stopped':'running',
  process_owner:i===3?'platform':'managed'
}))
const probe=String.raw`
let tries=0;
const timer=setInterval(async()=>{
  if(++tries>80)clearInterval(timer);
  if(document.querySelectorAll('.fstate').length!=5)return;
  clearInterval(timer);
  const result=[...document.querySelectorAll('.fstate')].map(el=>el.innerText)
  document.body.classList.add('station-module')
  const luminance=rgb=>rgb.match(/\d+/g).slice(0,3).reduce((s,c,i)=>{
    const v=Number(c)/255
    return s+[.2126,.7152,.0722][i]*(v<=.04045?v/12.92:((v+.055)/1.055)**2.4)
  },0)
  const release=document.querySelector('#pluginStatus')
  if(release?.innerText!=='已是最新'||document.querySelector('#forceSingle')||
    document.querySelector('#nodeStatus')?.innerText!=='版本未上报'||!document.querySelector('#downloadNode'))throw Error('Missing distinct version states')
  for(const theme of ['night','light','night']){
    document.documentElement.dataset.theme=theme
    const panel=release.closest('.releaseRow')
    const bg=luminance(getComputedStyle(panel).backgroundColor)
    const fg=luminance(getComputedStyle(panel.querySelector('strong')).color)
    const status=luminance(getComputedStyle(release).color)
    if((bg<.2)!==(theme==='night')||(Math.max(bg,fg)+.05)/(Math.min(bg,fg)+.05)<4.5||
       (Math.max(bg,status)+.05)/(Math.min(bg,status)+.05)<4.5||panel.scrollWidth>panel.clientWidth+1)
      throw Error('Unreadable plugin status in '+theme)
  }
  const waitTick=()=>new Promise(r=>setTimeout(r,30))
  for(const [index,expected] of [[1,'已是最新'],[2,'有新版'],[3,undefined],[4,'有新版']]){
    document.querySelectorAll('.fstate')[index].closest('button').click()
    await waitTick()
    if(document.querySelector('#nodeStatus')?.innerText!==expected||
       !!document.querySelector('#upgradeNode')!==(index===4)||
       !!document.querySelector('#downloadNode')!==(index===2))throw Error('Wrong node action '+index)
  }
  if(location.search.includes('platform')){document.title=JSON.stringify(result);return}
  for(const name of ['waiting','started']){
    document.querySelectorAll('.fstate')[name==='waiting'?0:1].closest('button').click()
    await waitTick()
    const click=text=>[...document.querySelectorAll('button')].find(b=>b.innerText===text&&b.offsetWidth).click()
    click('安装与接入')
    await waitTick()
    click('更改部署方式')
    await waitTick()
    const input=document.querySelector('dialog input[type=number]')
    result.push(input.value,input.checkValidity(),document.querySelector('#gamePortHint').textContent.includes('守护程序主动连接中心'))
    document.querySelector('dialog').close()
    await waitTick()
  }
  document.title=JSON.stringify(result)
},40)`
const server=createServer(async(req,res)=>{
  const p=new URL(req.url,'http://localhost').pathname
  if(p==='/workspace/admin/v2/fleet'){
    const platform=req.headers.referer.includes('platform')
    return res.end(JSON.stringify({actor:rows[0].id,role:platform?'platform':'owner',platform,nodeLatest:'5.18.4',nodeDigest:'fixture',name:'测试',plugin:{revision:0,latest:'0.9.7'},teams:[],spaces:[],grants:[],rows}))
  }
  if(!/^\/(v2\/(assets\/[\w.-]+|fleet.html)|[\w.-]+\.css)$/.test(p)){res.writeHead(404);return res.end()}
  try{
    const content=await readFile(join(web,p),'utf8')
    res.setHeader('Content-Type',(p.endsWith('.js')?'text/javascript':p.endsWith('.css')?'text/css':'text/html')+'; charset=utf-8')
    res.end(p.endsWith('.html')?content.replace('</body>','<script>'+probe+'</script></body>'):content)
  }catch{res.writeHead(404);res.end()}
})
await new Promise(r=>server.listen(0,'127.0.0.1',r))
try{
  for(const [role,width] of [['owner',1280],['platform',360]]){
  const {stdout}=await promisify(execFile)(edge,['--headless=new','--no-first-run','--disable-gpu','--disable-extensions','--window-size='+width+',900','--user-data-dir='+resolve(scratch,randomUUID()),'--virtual-time-budget=4500','--dump-dom','http://127.0.0.1:'+server.address().port+'/v2/fleet.html?'+role],{windowsHide:true,timeout:30000})
  const title=stdout.match(/<title>(.*?)<\/title>/)?.[1]
  console.log(title)
  assert.deepEqual(JSON.parse(title),role==='owner'?[...labels,'',false,true,'5341',true,true]:labels)
  }
}finally{server.close()}
