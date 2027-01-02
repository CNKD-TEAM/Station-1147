// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Use an isolated browser profile, the actual local assets, and synthetic release responses.
import assert from 'node:assert/strict'
import {createRequire} from 'node:module'
import {createHash} from 'node:crypto'
import {readFile} from 'node:fs/promises'
import {resolve,join} from 'node:path'
const [library,edge,dir,shots]=process.argv.slice(2)
const {chromium}=createRequire(import.meta.url)(resolve(library))
const browser=await chromium.launch({executablePath:edge,headless:true})
const root='https://station.test'
const releases=await readFile(new URL('../src/Station.Center/ClientReleases.cs',import.meta.url),'utf8')
const installed=releases.match(/const string Version = "(\d+\.\d+\.\d+)"/)?.[1]
assert.ok(installed,'installed client version')
const data=Buffer.alloc(356000,66)
const digest=createHash('sha256').update(data).digest('hex')
try{
  for(const platform of ['Windows','Android']){
    const ctx=await browser.newContext({locale:'zh-CN',userAgent:'StationLocal/'+platform,viewport:platform==='Windows'?{width:1280,height:850}:{width:360,height:720},acceptDownloads:true})
    let version='6.10.0',damaged=false,busy=false,available=true,downloads=0,override={}
    const errors=[]
    const page=await ctx.newPage()
    page.on('pageerror',x=>errors.push(x.message))
    page.setDefaultTimeout(5000)
    await page.route('**/*',async route=>{
      const url=new URL(route.request().url())
      if(url.origin!==root)throw Error('external request')
      const path=url.pathname
      if(path==='/workspace/site-profile')return route.fulfill({json:{siteName:'站点 1147',captcha:{}}})
      if(path.startsWith('/workspace/'))return route.fulfill({status:401,json:{}})
      if(path==='/downloads/client-update/'+platform.toLowerCase()){
        const tag='D.'+version.replace(/\.0$/,'')
        if(!available)return route.fulfill({status:503})
        return route.fulfill({json:{platform:platform.toLowerCase(),tag,version,notes:'更新说明示例',sha256:digest,size:data.length,url:'/downloads/Station-1147-'+tag+'-'+platform+(platform==='Windows'?'.exe':'.apk'),...override}})
      }
      if(path.startsWith('/downloads/Station-1147-')){
        if(busy){await new Promise(r=>setTimeout(r,400));return route.abort()}
        return route.fulfill({body:damaged?Buffer.alloc(data.length,65):data})
      }
      try{return await route.fulfill({path:join(dir,path)})}catch{return route.fulfill({status:404})}
    })
    page.on('download',()=>downloads++)
    await page.goto(root+'/workspace.html')
    await page.waitForSelector('dialog.client-release[open]')
    assert.match(await page.locator('dialog.client-release').innerText(),/D\.6\.10/)
    await page.evaluate(()=>Promise.all(document.getAnimations().filter(a=>a.effect?.target?.matches('dialog.client-release')).map(a=>a.finished)))
    await page.screenshot({path:join(shots,platform+'-prompt.png')})
    await page.getByText('稍后提醒',{exact:true}).click()
    await page.reload()
    await page.waitForLoadState('networkidle')
    assert.equal(await page.locator('dialog.client-release').count(),0)
    await page.locator('#signIn [data-client-update] a').click()
    await page.waitForSelector('[data-download-update]')
    await page.screenshot({path:join(shots,platform+'-update.png')})
    damaged=true
    await page.click('[data-download-update]')
    await page.waitForSelector('text=下载或校验失败',{state:'visible'})
    assert.equal(downloads,0)
    busy=true
    await page.click('[data-download-update]')
    await page.getByText('取消下载',{exact:true}).click()
    await page.waitForSelector('text=下载已取消')
    assert.equal(downloads,0)
    busy=damaged=false
    const [result]=await Promise.all([page.waitForEvent('download'),page.click('[data-download-update]')])
    assert.deepEqual(await readFile(await result.path()),data)
    assert.equal(downloads,1)
    assert.ok(result.suggestedFilename().endsWith(platform==='Windows'?'.exe':'.apk'))
    for(const candidate of [installed,'6.4.4','6.4.0','6.3.99']){
      version=candidate;await page.reload()
      await page.waitForSelector('text=当前已是最新版本')
      assert.equal(await page.locator('[data-download-update]').count(),0)
    }
    available=false;await page.reload();await page.waitForSelector('text=无法完成版本检查')
    available=true;version='7.0.1'
    await page.click('#versionPanel button')
    await page.waitForSelector('[data-download-update]')
    for(override of [{url:'https://other.test/file'},{size:0},{size:100663297},{tag:'D.7.0.2'},{platform:'other'},{sha256:'invalid'}]){
      await page.reload()
      await page.waitForSelector('text=无法完成版本检查')
      assert.equal(await page.locator('[data-download-update]').count(),0)
    }
    override={}
    await page.goto(root+'/workspace.html')
    await page.waitForSelector('dialog.client-release[open]')
    assert.match(await page.locator('dialog.client-release').innerText(),/D\.7\.0\.1/)
    const [direct]=await Promise.all([page.waitForEvent('download'),page.click('dialog [data-download-update]')])
    assert.deepEqual(await readFile(await direct.path()),data)
    await page.locator('dialog.client-release').getByText('关闭',{exact:true}).click()
    await page.reload()
    await page.waitForLoadState('networkidle')
    assert.equal(await page.locator('dialog.client-release').count(),0)
    if(platform==='Android'){
      // Use a memory sink to verify the exact bytes handed to the app's file picker.
      await page.addInitScript(()=>{
        if(location.search==='?installer')return
        window.StationFiles={
          begin(name,size){window.saved={name,size,chunks:[]};return true},
          append(chunk){window.saved.chunks.push(chunk);return true},
          finish(){window.saved.complete=true},
          cancel(){window.saved=null}
        }
      })
      await page.goto(root+'/client-update.html')
      await page.click('[data-download-update]')
      await page.waitForFunction(()=>window.saved?.complete)
      const saved=await page.evaluate(()=>window.saved)
      assert.equal(saved.name,'Station-1147-D.7.0.1-Android.apk')
      assert.equal(saved.size,data.length)
      assert.ok(saved.chunks.length>1)
      assert.deepEqual(Buffer.concat(saved.chunks.map(s=>Buffer.from(s,'base64'))),data)
      await page.addInitScript(()=>{
        window.StationFiles={
          begin(name,size){window.update={name,size,chunks:[]};return true},
          append(chunk){window.update.chunks.push(chunk);return true},
          installUpdate(hash){window.update.digest=hash;return true},
          finish(){window.update.picker=true},
          cancel(){window.update=null}
        }
      })
      await page.goto(root+'/client-update.html?installer')
      await page.getByText(/下载并安装 · /).click()
      await page.waitForFunction(()=>window.update?.digest)
      const update=await page.evaluate(()=>window.update)
      assert.equal(update.digest,digest)
      assert.equal(update.name,saved.name)
      assert.equal(update.picker,undefined)
      assert.deepEqual(Buffer.concat(update.chunks.map(s=>Buffer.from(s,'base64'))),data)
      await page.getByText('仅保存安装包').click()
      await page.waitForFunction(()=>window.update?.picker)
      assert.equal(await page.evaluate(()=>window.update.digest),undefined)
    }
    assert.deepEqual(errors,[])
    console.log('PASS',platform,'automatic prompt, defer, manual, integrity failure, abort, verified download, equal/older, recovery')
    await ctx.close()
  }
} finally {await browser.close()}
