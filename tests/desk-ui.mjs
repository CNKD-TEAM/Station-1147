// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import {createServer} from 'node:http'
import {readFile,writeFile} from 'node:fs/promises'
import {spawn} from 'node:child_process'
import {setTimeout as wait} from 'node:timers/promises'
import {join,resolve} from 'node:path'
import {randomUUID} from 'node:crypto'
import assert from 'node:assert/strict'
const [web,edge,scratch]=process.argv.slice(2)
const server=createServer(async(req,res)=>{
  const p=new URL(req.url,'http://localhost').pathname
  const json=x=>{res.setHeader('Content-Type','application/json');res.end(JSON.stringify(x))}
  if(p==='/workspace/admin/v2/fleet')return json({role:'owner',actor:'test',nodeLatest:'5.18.5',nodeDigest:'mock',teams:[],grants:[],spaces:[],plugin:{revision:1,minimum:'',latest:'0.9.12'},rows:[{id:'s1',name:'示例分服1服',game_kind:'classified',process_owner:'platform',deploy_mode:'mcsm',mcsm:false,duty:'owner',ever_connected:true,connected:true,players:2,plugin_version:'0.9.12'},{id:'s3',ever_connected:true,name:'绑定服',game_kind:'classified',plugin_version:'0.9.10',plugin_boot:'fixture',plugin_online:true,connected:true,offer:{ready:true,hint:'通过 MCSManager 更新'},panel_stamp:'fixtureStamp',panel_http:true,process_owner:'platform',deploy_mode:'mcsm',mcsm:true,duty:'owner',players:0,round_state:'waiting'},{id:'s2',name:'示例分服2服',game_kind:'classified',process_owner:'managed',node_version:'5.18.4',node_updater:true,connected:true,process_status:'running',desired_process:'running',game_session:'abc',process_control_v2:true,process_ack_revision:2,revision:2,round_state:'waiting',host_boot:1,game_pid:912,recent:true,duty:'owner',ever_connected:true,players:0}]})
  if(p==='/workspace/admin/v2/fleet/s3/plugin-update'){
    let raw='';for await(const chunk of req)raw+=chunk
    const b=JSON.parse(raw)
    assert.equal(b.panelStamp,'fixtureStamp');assert.equal(b.resume,true);assert.equal(b.boot,'fixture');assert.equal(b.allowHttp,true)
    return json({target:'0.9.12'})
  }
  if(p==='/workspace/admin/v2/fleet/s1/desk'){
    let raw='';for await(const chunk of req)raw+=chunk
    const b=JSON.parse(raw)
    assert.equal(b.action,'discover');assert.equal(b.address,'http://mc.example:23333');assert.equal(b.allowHttp,true)
    return json({items:[{instance:'b'.repeat(32),daemon:'a'.repeat(32),host:'game.example:24444',name:'测试实例',status:3}]})
  }
  if(p==='/workspace/admin/v2/fleet/s2/desk')return json({items:[{name:'example.txt',size:16,readable:true}],total:1})
  if(p==='/workspace/admin/overview'&&req.headers.referer?.includes('fleet'))return json({role:'owner',workspace:{owns:true},servers:[],granted:[]})
  if(p==='/workspace/site-profile')return json({siteName:'站点 1147',captcha:{login:true,ready:true,endpoint:'/cap/'}})
  if(!/^\/(vendor\/cap\/|features\/|v2\/(assets\/)?)?[\w.-]+\.(js|html|css)$/.test(p)){res.writeHead(401);return res.end()}
  try{
    const content=await readFile(join(web,p),'utf8')
    res.setHeader('Content-Type',(p.endsWith('.js')?'text/javascript':p.endsWith('.css')?'text/css':'text/html')+'; charset=utf-8')
    res.end(content)
  }catch{res.writeHead(404);res.end()}
})
await new Promise(r=>server.listen(0,'127.0.0.1',r))
const profile=resolve(scratch,randomUUID())
const desktop=spawn(edge,['--headless=new','--no-first-run','--disable-gpu','--disable-extensions','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{windowsHide:true,stdio:'ignore'})
let socket
try{
  let page
  for(let i=0;i<60&&!page;i++){
    await wait(100)
    try{
      const port=parseInt(await readFile(join(profile,'DevToolsActivePort'),'utf8'))
      const pages=await (await fetch('http://127.0.0.1:'+port+'/json')).json()
      page=pages.find(p=>p.type==='page')
    }catch{}
  }
  socket=new WebSocket(page.webSocketDebuggerUrl)
  await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject})
  let id=0
  const cdp=(method,params={})=>new Promise((resolve,reject)=>{
    socket.onmessage=({data})=>{
      const packet=JSON.parse(data)
      if(packet.id===id)packet.error?reject(Error(packet.error.message)):resolve(packet.result)
    }
    socket.send(JSON.stringify({id:++id,method,params}))
  })

  const evaluate=async expression=>(await cdp('Runtime.evaluate',{expression,returnByValue:true})).result.value
  for(const width of [320,800,1400]){
    await cdp('Emulation.setDeviceMetricsOverride',{width,height:510,mobile:width<500,deviceScaleFactor:1})
    for(const path of ['v2/fleet.html?area=process&server=s1','v2/fleet.html?area=files&server=s2','workspace.html?login=owner','v2/fleet.html?server=s3','v2/fleet.html?server=s2']){
      await cdp('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+'/'+path})
      await wait(750)
      let result=await evaluate(`[document.documentElement.scrollWidth,document.body.innerText.slice(-170),!!document.querySelector('.binding-form'),!!document.querySelector('.desk .entry'),document.querySelector('cap-widget')?.getBoundingClientRect().width]`)
      assert.ok(result[0]<=width)
      if(path.includes('process')){
        assert.ok(result[2])
        await evaluate(`window.fill=(e,s)=>{e.value=s;e.dispatchEvent(new Event('input'));e.dispatchEvent(new Event('change'))};
        window.addr=document.querySelector('.binding-form input[type=url]');window.key=document.querySelector('.binding-form input[type=password]');
        fill(addr,'http://mc.example:23333/#/instances/terminal?daemonId='+'a'.repeat(32)+'&instanceId='+'b'.repeat(32))`)
        assert.ok(await evaluate("key.disabled&&document.body.innerText.includes('HTTP')&&document.querySelector('.binding-form input[spellcheck]').value==='a'.repeat(32)"))
        await evaluate(`fill(document.querySelector('.binding-form input[spellcheck]'),'a'.repeat(32)+'&instanceId')`)
        assert.ok(await evaluate("document.querySelector('.binding-form input[spellcheck]').value==='a'.repeat(32)"))
        await evaluate("document.querySelector('.http-warning input').click()")
        assert.ok(await evaluate("!key.disabled"))
        await evaluate("document.querySelector('.desk>button[type=button]').click();fill(addr,'http://mc.example:23333')")
        assert.ok(await evaluate("key.disabled&&!document.querySelector('.http-warning input').checked"))
        await evaluate("document.querySelector('.http-warning input').click()")
        await wait(60)
        await evaluate("fill(key,'mock-only');document.querySelector('.binding-form').requestSubmit()")
        await wait(250)
        assert.ok(await evaluate("document.querySelector('.desk .choice')?.innerText.includes('game.example:24444')"))
        await evaluate("document.querySelector('.desk .choice').click()")
        assert.ok(await evaluate("document.body.innerText.includes('已选 测试实例')&&document.documentElement.scrollWidth<=innerWidth"))
        await evaluate("fill(addr,'https://another.example')")
        assert.ok(await evaluate("!key.value&&!document.querySelector('.desk .choice')"))
      }
      else if(path.endsWith('server=s3')){
        await evaluate("document.querySelector('.releaseRow button.primary').click()")
        await wait(350)
        assert.ok(await evaluate("document.querySelector('.station-choice[open]')?.innerText.includes('HTTP')&&document.querySelector('.station-choice[open]').innerText.includes('Station/Backups')"))
        await evaluate("document.querySelector('.station-choice .choice-cancel').click()")
      }
      else if(path.endsWith('server=s2')&&!path.includes('files'))assert.ok(await evaluate("document.querySelector('#upgradeNode')?.disabled===false&&document.querySelector('#downloadNode')?.closest('details')?.open===false"))
      else if(path.includes('files'))assert.ok(result[3])
      else assert.ok(result[4]>200&&result[4]<width)
      console.log('PASS',width,path)
      await writeFile(join(scratch,'desk-'+width+'-'+path.slice(-2)+'.png'),Buffer.from((await cdp('Page.captureScreenshot',{format:'png'})).data,'base64'))
    }
  }
}finally{socket?.close();desktop.kill();server.close()}

