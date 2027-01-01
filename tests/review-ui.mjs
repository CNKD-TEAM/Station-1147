// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Local component exercise with synthetic tickets only. No account and no mutations.
import assert from 'node:assert/strict'
import {createRequire} from 'node:module'
import {join,resolve} from 'node:path'
const [library,edge,dir,shots]=process.argv.slice(2)
const {chromium}=createRequire(import.meta.url)(resolve(library))
const browser=await chromium.launch({executablePath:edge,headless:true})
try{
 for(const width of [320,360,390,430,1200]){
   const ctx=await browser.newContext({viewport:{width,height:820},locale:'zh-CN',hasTouch:width<600,isMobile:width<600})
   const page=await ctx.newPage()
   const errors=[]
   page.setDefaultTimeout(4500)
   page.on('pageerror',x=>errors.push(x.message))
   await page.route('**/*',async r=>{
     const {origin,pathname}=new URL(r.request().url())
     assert.equal(origin,'https://station.test')
     assert.equal(r.request().method(),'GET')
     if(pathname==='/workspace/admin/community'){
       const params=new URL(r.request().url()).searchParams
       assert.equal(params.get('uid'),'90001')
       assert.equal(params.get('server'),'fixture')
       const shared={player:'90001@classified',affected:['演示服'],at:'2026-01-01T12:00:00Z',active_count:1}
       return r.fulfill({json:{more:false,rows:[
         {...shared,id:'one',state:'active',original:'独立处罚仍然有效'},
         {...shared,id:'two',state:'revoked',revoked:'2026-01-02T12:00:00Z',branch_batch:'two',native_ban:true,native_release:'conflict',original:'原生记录'}
       ]}})
     }
     if(pathname==='/workspace/site-profile')return r.fulfill({json:{siteName:'测试站点',appealContacts:'维权群 123456\n邮箱 demo@example.org',captcha:{}}})
     if(pathname.startsWith('/workspace/'))return r.fulfill({status:401,json:{}})
     try{return await r.fulfill({path:join(dir,pathname)})}catch{return r.fulfill({status:404})}
   })
   await page.goto('https://station.test/workspace.html')
   await page.waitForSelector('#signIn')
   await page.evaluate(()=>{
     const byId=id=>document.getElementById(id)
     byId('signIn').hidden=true
     byId('console').hidden=false
     byId('appeals').hidden=false
     byId('title').textContent='申诉工单'
     byId('nav').replaceChildren(Object.assign(document.createElement('button'),{textContent:'封禁管理'}))
     byId('nav').firstChild.dataset.page='bans'
     state.view={reviewer:true,platform:true}
     state.active='appeals'
     const record={nickname:'测试玩家'+('Name'.repeat(12)),player:'90001@classified',source:'站点申诉',created:new Date().toISOString(),server_id:'fixture',proposal_id:'proposal',status:'pending',intake_name:'测试记录员',original:'演示原因',body:'申请核对原始记录',image_count:0}
     appealQueue=[{...record,id:'one'},{...record,id:'two',conflicted:true},{...record,id:'three',status:'closed',outcome:'revoke'}]
     el('ticketSearch').oninput=filterTickets
     renderAppeals()
   })
   const single=page.locator('.ticket:visible')
   assert.equal(await single.count(),1)
   await single.locator('summary').click()
   assert.match(await single.innerText(),/demo@example.org/)
   await single.getByText('核对本服其余限制').click()
   const dialog=page.locator('.ban-dialog[open]')
   await dialog.getByText('独立处罚仍然有效').waitFor()
   assert.equal(await dialog.locator('.restriction-entry').count(),2)
   assert.match(await dialog.innerText(),/原生名单不匹配/)
   assert.equal(await dialog.getByText('核对后重试').count(),0)
   await dialog.getByText('关闭',{exact:true}).click()
   await single.locator('textarea').fill('尚未提交的复核意见')
   assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),'ticket overflow '+width)
   if(width===390||width===1200)await page.screenshot({path:join(shots,'review-'+width+'.png')})
   await page.fill('#ticketSearch','90001')
   await page.click('#appealOther')
   await single.locator('summary').click()
   assert.equal(await single.locator('textarea').count(),0)
   assert.match(await single.innerText(),/回避/)
   await page.click('#appealClosed')
   assert.match(await single.innerText(),/已解封/)
   await page.click('#appealPending')
   assert.equal(await single.locator('textarea').inputValue(),'尚未提交的复核意见')
   assert.equal(await page.locator('#ticketSearch').inputValue(),'90001')
   await page.fill('#ticketSearch','不存在的条件')
   assert.ok(await page.locator('#ticketNoMatch').isVisible())
   assert.equal(await single.count(),0)
   assert.deepEqual(errors,[])
   console.log('PASS review',width,'scope, contacts, recusal, tabs, query and draft')
   await ctx.close()
 }
}finally{await browser.close()}
