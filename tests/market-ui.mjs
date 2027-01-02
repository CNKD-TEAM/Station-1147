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
   if(url.pathname==='/')return r.fulfill({contentType:'text/html',body:'<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">'+styles.map(x=>'<link rel="stylesheet" href="'+x+'">').join('')+'<main class="main"><div class="content"><h1>插件市场</h1><p id="status"></p><section id="market"></section></div></main><button hidden id="voiceShortcut"></button>'})
   if(styles.includes(url.pathname))return r.fulfill({contentType:'text/css',body:read(site+url.pathname)})
   return r.abort()
 })
 await page.goto('https://local.test/')
 await page.evaluate(({view,hash,plugin})=>{
    window.el=id=>document.getElementById(id)
    window.set=(id,msg)=>el(id).textContent=msg
    window.calls=[]
    window.api=async (path,args)=>{
       calls.push([path,args])
       if(path.endsWith('/web'))return {raw:view,groups:[{name:'高管',id:'g',permissions:['view']}],grants:plugin.permissions.map(p=>p.id)}
       if(path.endsWith('/voice'))return {rows:[{id:'s1',listeners:1,online:3,connected:true}]}
       return {plugins:[plugin],hashes:{web:hash},owner:true,servers:[{id:'s0',name:'离线服',online:null},{id:'s1',name:'本地演示服',installed:true,automatic:true,branch:'g',branch_name:'演示组',grants:plugin.permissions.map(p=>p.id),connected:true,listeners:1}]}
    }
 },{view,hash,plugin})
 await page.addScriptTag({content:read(site+'/features/market.js')})
 await page.evaluate(()=>StationMarket.open())
 const click=name=>page.getByRole('button',{name,exact:true}).click()
 const test=async name=>{
   await page.screenshot({path:resolve(process.argv[4], name+'-'+width+'.png')})
   const info=await page.evaluate(()=>({width:document.documentElement.scrollWidth,status:el('status').textContent}))
   assert.ok(info.width<=width+1,JSON.stringify(info))
   assert.equal(info.status,'')
 }
 await test('market')
 await click('打开管理页')
 await test('studio')
 const wav=Buffer.alloc(16044)
 wav.write('RIFF');wav.writeUInt32LE(16036,4);wav.write('WAVEfmt ',8);wav.writeUInt32LE(16,16);wav.writeUInt16LE(1,20);wav.writeUInt16LE(1,22);wav.writeUInt32LE(8000,24);wav.writeUInt32LE(16000,28);wav.writeUInt16LE(2,32);wav.writeUInt16LE(16,34);wav.write('data',36);wav.writeUInt32LE(16000,40)
 await page.locator('input[type=file]').setInputFiles({name:'local.wav',mimeType:'audio/wav',buffer:wav})
 await click('确认广播')
 assert.equal(await page.evaluate(()=>calls.find(x=>x[1]?.action==='start')[1].server),'s1')
 await click('管理组权限')
 await test('grants')
 await page.locator('input[value=record]').check()
 await click('保存权限')
 assert.ok(await page.evaluate(()=>calls.some(x=>x[1]?.action==='grant'&&x[1].permissions.includes('record'))))
 await click('返回市场')
 await page.locator('summary').click()
 await click('卸载插件')
 assert.ok(await page.evaluate(()=>calls.some(x=>x[1]?.action==='uninstall'&&x[1].server==='s1')))
 assert.deepEqual(errors,[])
 console.log('PASS',width,'layout, grants, upload, submit, remove')
 await page.close()
}
}finally{await browser.close()}
