// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Pass a path to playwright-core and the browser executable. The fixture uses synthetic, public-only data.
import {createRequire} from 'node:module'
import {readFile,mkdir} from 'node:fs/promises'
import {createServer} from 'node:http'
import {resolve,join,extname} from 'node:path'
import {fileURLToPath} from 'node:url'
import assert from 'node:assert/strict'
const [library,edge,output] = process.argv.slice(2)
const {chromium}=createRequire(import.meta.url)(resolve(library))
const root=fileURLToPath(new URL('../src/Station.Center/wwwroot/',import.meta.url))
const mime={'.html':'text/html;charset=utf-8','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png','.wasm':'application/wasm'}
const contacts=['维权群 11223344','QQ 55667788','微信 Example','邮箱 demo@example.org','Telegram @example','Discord demo','网址 https://example.org/'+('x'.repeat(109)),'标签 <b>text</b>'].join('\n')
let fail=false
const sent=[]
const server=createServer(async(req,res)=>{
 const path=new URL(req.url,'http://localhost').pathname
 if(req.method!=='GET')sent.push(req.method+' '+path)
 if(path==='/workspace/site-profile'){
    res.writeHead(fail?503:200,{'Content-Type':'application/json'})
    return res.end(JSON.stringify({siteName:'站点 1147',siteDescription:'游戏服务器管理中心',appealContacts:contacts,supportEmail:'demo@example.org',captcha:{}}))
 }
 if(path.startsWith('/workspace/')){res.writeHead(401,{'Content-Type':'application/json'});return res.end('{}')}
 const file=path==='/'?'/index.html':path
 if(/^\/[a-z0-9_./-]+$/i.test(file)&&!file.includes('..')&&mime[extname(file)])try{
   const body=await readFile(join(root,file))
   res.writeHead(200,{'Content-Type':mime[extname(file)]});return res.end(body)
 }catch{}
 res.writeHead(404);res.end()
})
await new Promise(ok=>server.listen(Number(process.env.STATION_PREVIEW_PORT||0),'127.0.0.1',ok))
const base='http://127.0.0.1:'+server.address().port
if(process.env.STATION_PREVIEW_PORT){console.log(base);await new Promise(()=>{})}
const browser=await chromium.launch({executablePath:edge,headless:true})
const errors=[]
try{
 await mkdir(output,{recursive:true})
 for(const [width,height,lang] of [[1440,960,'zh-CN'],[320,512,'ru-RU'],[360,580,'fr-FR'],[390,810,'zh-CN'],[430,750,'es-MX'],[760,395,'en-GB']]){
    const mobile=width<900
    const context=await browser.newContext({locale:lang,viewport:{width,height},hasTouch:mobile,isMobile:mobile,
      colorScheme:width===360?'dark':'light',userAgent:mobile?'Mozilla/5.0 (Linux; Android 13) AppleWebKit/537.36 Chrome/114 Mobile MQQBrowser/13.6 QQ/9.1.0':undefined})
    const page=await context.newPage()
    page.setDefaultTimeout(4500)
    page.on('pageerror',e=>errors.push(e.message))
    const fit=async(name)=>assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),name+' overflow '+width)
    const shot=async(name)=>page.screenshot({path:join(output,name+'-'+width+'.png')})
    await page.goto(base)
    assert.equal(await page.locator('form').count(),0)
    assert.ok(await page.locator('.diagram').evaluate(i=>i.naturalWidth>0))
    await fit('home');await shot('home')
    for(const name of ['live','bans','fleet']){
      await page.locator('[data-feature='+name+']').click()
      await page.waitForFunction(name=>document.querySelector('#screen').src.endsWith(name+'.png')&&document.querySelector('#screen').naturalWidth>0,name)
    }
    await page.locator('header [data-appeal-link]').click()
    await page.waitForSelector('.contact-line')
    assert.equal(await page.locator('.contact-line').count(),8)
    assert.equal(await page.locator('.contact-line b').count(),0)
    const expected=lang==='zh-CN'?lang:lang.slice(0,2)
    assert.equal(await page.locator('html').getAttribute('lang'),expected)
    await fit('appeal');await shot('appeal')
    for(const code of ['zh-CN','zh-TW','en','ru','es','fr','de','ja','ko','pt','vi','id','tr']){
        await page.selectOption('#appealLanguage',code)
        assert.ok(await page.evaluate(()=>Array.from(document.querySelectorAll('[data-i18n]')).every(n=>n.textContent.trim()&&!n.textContent.includes('undefined'))))
        await fit('language '+code)
    }
    await page.selectOption('#appealLanguage',expected)
    for(const key of ['uid','server','time','reason'])await page.fill('[data-field='+key+']','fixture-'+key)
    await page.evaluate(()=>Object.defineProperty(navigator,'clipboard',{value:undefined,configurable:true}))
    await page.click('#copyDraft')
    assert.match(await page.inputValue('#appealManual'),/fixture-reason/)
    await page.goto(base+'/workspace.html?appeal=1&login=member')
    await page.waitForSelector('#publicAppeal[open] summary')
    assert.equal(await page.locator('#publicAppeal').getAttribute('lang'),expected)
    await fit('login');await shot('login')
    assert.ok(await page.locator('summary[data-i18n]').evaluate(n=>n.getBoundingClientRect().top>=0))
    if(mobile){
      const cdp=await context.newCDPSession(page)
      const swipe=async(start,end)=>{
        for(let i=0;i<=10;i++) {
          await cdp.send('Input.dispatchTouchEvent',{type:i?'touchMove':'touchStart',touchPoints:[{x:width/2,y:start+(end-start)*i/10}]})
          await page.waitForTimeout(22)
        }
        await cdp.send('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]}); await page.waitForTimeout(320)
      }
      await swipe(height-55,80)
      assert.ok(await page.evaluate(()=>window.scrollY>30),'touch scroll down')
      await swipe(80,height-55)
      await page.evaluate(()=>window.scrollTo(0,0))
    }
    await page.locator('[data-appeal-close]').first().click()
    assert.equal(await page.locator('#publicAppeal').evaluate(n=>n.open),false)
    assert.ok(!page.url().includes('appeal=1')&&page.url().includes('login=member'))
    await page.fill('#email','member@example.org')
    await page.locator('#publicAppeal summary').click()
    await page.locator('[data-appeal-close]').last().click()
    assert.equal(await page.inputValue('#email'),'member@example.org')
    assert.equal(await page.locator('#publicAppeal').evaluate(n=>n.open),false)
    if(width===320){
      fail=true
      await page.goto(base+'/appeal.html')
      await page.waitForSelector('#publicChannels button')
      fail=false
      await page.click('#publicChannels button')
      await page.waitForSelector('.contact-line')
    }
    console.log('PASS',width,height,lang,'navigation, 13 languages, long contacts, copy fallback, scrolling and close')
    await context.close()
 }
 assert.deepEqual(errors,[])
 assert.deepEqual(sent,[])
} finally {await browser.close();server.close()}
