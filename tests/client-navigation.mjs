// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Exercise the actual packaged workspace and Vue pages against a local, synthetic login.
import assert from 'node:assert/strict'
import {createRequire} from 'node:module'
import {readFile} from 'node:fs/promises'
import {join,resolve} from 'node:path'

const [library,edge,dir]=process.argv.slice(2)
const {chromium}=createRequire(import.meta.url)(resolve(library))
const manifest=JSON.parse(await readFile(join(dir,'client-manifest.json'),'utf8'))
const paths=new Set(manifest.files.map(f=>'/'+f.path))
const root='https://station.test'
const browser=await chromium.launch({executablePath:edge,headless:true})
try{
  for(const [platform,role,width] of [['Android','member',360],['Windows','owner',1360]]){
    const ctx=await browser.newContext({viewport:{width,height:820},userAgent:'StationLocal/'+platform,serviceWorkers:'block'})
    const page=await ctx.newPage()
    page.setDefaultTimeout(10000)
    const wrapper=platform==='Android'?'Station.Player.Android/LocalActivity.java':'Station.Workbench.Windows/LocalClient.cs'
    const source=await readFile(new URL('../src/'+wrapper,import.meta.url),'utf8')
    const origin=source.match(/(?:CAP_ORIGIN|CapOrigin)="([^"]+)"/)[1]
    const policy=source.match(/default-src 'self';[^\n]+base-uri 'none'/)[0].replace(/"\+(CAP_ORIGIN|CapOrigin)\+"/,origin)
    const id='00000000-0000-4000-8000-000000000001'
    const server={id,name:'示例服',game_kind:'classified',online:true}
    const permissions=['live.read','penalty.read']
    const model={role,actor:'demo',name:'示例管理员',granted:permissions,workspace:{id,name:'示例空间',owns:role==='owner',code:'demo'},
      servers:[server],members:[],groups:[],choices:[],duties:[],available:permissions}
    const errors=[]
    let logins=0,reads=0,expired=false,denied=false
    page.on('pageerror',error=>errors.push(error.message))
    ctx.on('page',()=>errors.push('unexpected new window'))
    await ctx.route('**/*',async route=>{
      const request=route.request()
      const {origin,pathname}=new URL(request.url())
      if(origin!==root || (request.isNavigationRequest()&&!manifest.routes.includes(pathname))){
        errors.push('outside client routes: '+pathname)
        return route.abort()
      }
      if(paths.has(pathname))return route.fulfill({path:join(dir,pathname),headers:{'Content-Security-Policy':policy,'Cache-Control':'no-store'}})
      if(pathname==='/workspace/site-profile')return route.fulfill({json:{siteName:'测试站点',captcha:{}}})
      if(pathname==='/workspace/client-login'){
        logins++
        return route.fulfill({json:{},headers:{'Set-Cookie':'fixture=active; Secure; HttpOnly; SameSite=Strict; Path=/workspace/'}})
      }
      if(pathname.startsWith('/workspace/admin/')){
        if(expired||!(await request.headerValue('cookie'))?.includes('fixture=active'))return route.fulfill({status:401,json:{}})
        if(pathname==='/workspace/admin/overview')return route.fulfill({json:model})
        if(pathname==='/workspace/admin/native-renew')return route.fulfill({status:204})
        if(pathname==='/workspace/admin/v2/live'){
          if(denied)return route.fulfill({status:403,json:{}})
          reads++
          const players=[{uid:'12345',nickname:'示例玩家',session:'fixture',isProtected:false,ambiguous:false}]
          return route.fulfill({json:{actor:model.actor,role,name:model.name,workspace:model.workspace.name,scope:id,
            permissions,servers:[{...server,connected:true,seen:new Date().toISOString(),ttl:30000,players}]}})
        }
        if(pathname==='/workspace/admin/v2/players')return route.fulfill({json:{rows:[],more:false}})
      }
      return route.fulfill({status:404,json:{}})
    })
    try{
      await page.goto(root+'/workspace.html?client=app&login='+role)
      await page.fill('#email','member@example.org')
      await page.fill('#password','local-fixture')
      await page.click('#submitAccount')
      await page.locator('#quickGrid button').first().waitFor()
      const nav=page.locator('#nav')
      for(const link of await nav.locator('a[href]').all()){
        const url=new URL(await link.getAttribute('href'),page.url())
        assert.ok(url.origin===root&&manifest.routes.includes(url.pathname),'unbundled navigation: '+url.pathname)
      }
      const live=page.locator('main .scope')
      await page.locator('#quickGrid button').filter({hasText:'实时玩家'}).click()
      await live.waitFor()
      assert.equal(new URL(page.url()).hash,'#/live')
      assert.match(await page.locator('main').innerText(),/示例玩家/)
      await page.goBack()
      await page.locator('#quickGrid button').filter({hasText:'玩家目录'}).click()
      await page.locator('#directory-search').waitFor()
      assert.equal(new URL(page.url()).hash,'#/players')
      if(platform==='Android')await page.locator('.quick-dock [data-destination=live]').click()
      else{
        const link=page.locator('#module-nav [data-route=live]')
        await link.waitFor({state:'attached'})
        if(!await link.isVisible())await page.locator('[aria-controls="module-nav"]').click()
        await link.click()
      }
      await live.waitFor()
      await page.goBack()
      await page.locator('#directory-search').waitFor()
      await page.goBack()
      if(platform==='Android')await page.locator('.quick-dock [data-destination=live]').click()
      else{
        const link=nav.locator('[data-route=live]')
        await link.waitFor({state:'attached'})
        if(!await link.isVisible())await page.locator('#mobileMenu').click()
        await link.click()
      }
      await live.waitFor()
      assert.ok(reads>=3)
      denied=true
      await page.reload()
      await page.getByText('当前身份没有访问权限。').waitFor()
      await page.locator('.welcome a[href="/workspace.html"]').click()
      await page.locator('#quickGrid button').first().waitFor()
      denied=false
      expired=true
      await page.locator('#quickGrid button').filter({hasText:'实时玩家'}).click()
      await page.locator('#signIn #email').waitFor()
      assert.equal(new URL(page.url()).pathname,'/workspace.html')
      assert.equal(logins,1)
      assert.deepEqual(errors,[])
      console.log(platform,role,'PASS: single login, live roster, directory, back, menu, denied access, expired login kept in client')
    }catch(error){
      console.error(platform,page.url(),errors,await page.locator('#authStatus,#status').allTextContents(),error.message.slice(0,300))
      throw error
    }finally{await ctx.close()}
  }
}finally{await browser.close()}
