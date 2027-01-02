// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
import {createRequire} from 'node:module'
import {fileURLToPath} from 'node:url'
const {chromium}=createRequire(import.meta.url)(resolve(process.argv[2]))
import fs from 'node:fs'
import assert from 'node:assert/strict'
import {createHash} from 'node:crypto'
import {resolve} from 'node:path'
const src=fileURLToPath(new URL('../src',import.meta.url))
const site=src+'/Station.Center/wwwroot'
const read=f=>fs.readFileSync(f,'utf8')
const html=read(site+'/workspace.html')
const styles=Array.from(html.matchAll(/<link rel="stylesheet" href="([^?"]+)/g),m=>m[1])
const view=read(src+'/Station.Voice.Classified/market/web.json')
const hash=createHash("sha256").update(view).digest("hex").toUpperCase()
const plugin=JSON.parse(read(src+'/Station.Voice.Classified/market/plugin.json'))
const browser=await chromium.launch({executablePath:process.argv[3],headless:true})
try{
for(const width of [360,1280]){
 const page=await browser.newPage({viewport:{width,height:900}})
 const errors=[]
 page.on('pageerror',e=>errors.push(e.message))
 page.on('dialog',d=>d.accept())
 page.setDefaultTimeout(4500)
 await page.route('**/*',async r=>{
   const url=new URL(r.request().url())
   if(url.pathname==='/')return r.fulfill({contentType:'text/html',body:'<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">'+styles.map(x=>'<link rel="stylesheet" href="'+x+'">').join('')+'<main class="main"><div class="content"><h1>开发者中心</h1><p id="status"></p><section id="developer"></section><section id="market" hidden></section></div></main><button hidden id="voiceShortcut"></button>'})
   if(styles.includes(url.pathname))return r.fulfill({contentType:'text/css',body:read(site+url.pathname)})
   return r.abort()
 })
 await page.goto('https://local.test/')
 await page.evaluate(({plugin,hash})=>{
    window.el=id=>document.getElementById(id)
    window.set=(id,msg)=>el(id).textContent=msg
    window.calls=[]
    window.admin=true
    const devs=[{account_id:'a1',display_name:'测试团队',state:'approved',summary:'角色插件开发'}]
    const product={plugin:'roles',name:'角色工具',version:'1.0.0',management:false,cents:0,position:1,recommended:true,published:true,downloads:8,activated:0,allowed:['s1'],description:'新角色在下一局生效。'}
    const paid={...product,plugin:'voice',management:true,license:'custom',seats:2,cents:500,name:'游戏语音广播',recommended:false,position:8,allowed:[]}
    const model={platform:true,storage:true,devs,products:[product,paid],submissions:[{...product,status:'pending',id:'abc',digest:'D'.repeat(64)}],orders:[{name:'测试插件',id:'11112222333344445555666677778888',workspace:'示例服主',label:'示例服',status:'paid',method:'alipay',cents:500,created:new Date().toISOString()}],pay:{enabled:false,origin:'https://example.org',gateway:'https://bbs.sg65.cn/api/pay/',method:'alipay,wxpay',merchant:'',note:'',revision:1},review:{skip:[],config:{provider:'qwen',model:'qwen-plus',timeout_seconds:15},providers:{qwen:'https://example.org/v1/chat/completions'},logs:[]}}
    window.api=async (path,body)=>{
       if(body){calls.push(body);return {saved:true}}
       if(path.endsWith('developer'))return {...model,platform:admin}
       return {plugins:[plugin],owner:true,visible:true,offers:[product,paid],store:{method:'alipay,wxpay'},servers:[{id:'s1',name:'演示服一',online:8,allowed:false},{id:'s2',name:'演示服二',online:null,allowed:false}]}
    }
 },{plugin,hash})
 for(const part of ['developer','market'])await page.addScriptTag({content:read(site+'/features/'+part+'.js')})
 const click=text=>page.getByRole('button',{name:text,exact:true}).first().click()
 const snap=async name=>{
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),true,name+' overflow')
    await page.screenshot({path:resolve(process.argv[4],name+'-'+width+'.png'),fullPage:true})
 }
 await page.evaluate(()=>StationDeveloper.open())
 await snap('listings')
 await click('收款设置')
 await snap('payment')
 assert.equal(await page.locator('input[type=password]').count(),2)
 await click('插件审核 · 1')
 await click('AI 审核配置')
 await snap('review-ai')
 await click('免审白名单')
 await click('审核密钥与审计')
 await click('授权订单 · 1')
 await click('确认开通')
 assert.equal(await page.evaluate(()=>calls.at(-1).action),'activate')
 await page.evaluate(()=>{window.admin=false;return StationDeveloper.open('submit')})
 await page.getByLabel(/无需管理后台/).check()
 await page.getByText(/设置 management/).waitFor()
 await snap('submission')
 await page.evaluate(()=>{StationDeveloper.close();el('developer').hidden=true;el('market').hidden=false;document.querySelector('h1').textContent='插件市场';return StationMarket.open()})
 await snap('offers')
 assert.equal(await page.getByText('打开管理页',{exact:true}).count(),0)
 assert.equal(await page.getByText('下载安装包',{exact:true}).count(),1)
 await page.getByRole('checkbox',{name:'演示服二'}).check()
 await click('创建订单 · ¥5.00')
 assert.deepEqual(await page.evaluate(()=>calls.at(-1).servers),['s1','s2'])
 assert.deepEqual(errors,[])
 console.log('PASS developer, AI options, checkout, sales review, no-page and ordering',width)
 await page.close()
}
}finally{await browser.close()}
