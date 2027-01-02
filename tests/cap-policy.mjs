// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Exercise the packaged config and native CSP with a harmless local srcdoc. No verification service is contacted.
import assert from 'node:assert/strict'
import {randomBytes} from 'node:crypto'
import {createRequire} from 'node:module'
import {readFile} from 'node:fs/promises'
import {join,resolve} from 'node:path'
const [library,edge,dir]=process.argv.slice(2)
const {chromium}=createRequire(import.meta.url)(resolve(library))
const html=await readFile(join(dir,'workspace.html'),'utf8')
const config=await readFile(join(dir,'cap-widget-config.js'),'utf8')
const tag='src="/cap-widget-config.js"'
assert.equal(html.split(tag).length,2)
assert.ok(html.indexOf(tag)<html.indexOf('/vendor/cap/cap.min.js'))
const browser=await chromium.launch({executablePath:edge,headless:true})
try{
  {
    const file='Station.Workbench.Windows/LocalClient.cs'
    const native=await readFile(new URL('../src/'+file,import.meta.url),'utf8')
    assert.doesNotMatch(native,/WebView2|NavigateToString/)
    assert.match(native,/RandomNumberGenerator/)
    assert.ok(native.includes('/native-verify.html?app=windows'))
    // Keep running the old packaged-widget CSP check for already installed legacy clients.
    const policy="default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; worker-src 'self' blob:; connect-src 'self' blob: https://cap.example.org; frame-src 'none'; object-src 'none'; base-uri 'none'"
    assert.doesNotMatch(policy.match(/script-src [^;]+/)[0],/unsafe-inline|'unsafe-eval'|nonce-/)
    const page=await browser.newPage()
    let current=''
    await page.route('**/*',route=>{
      const url=new URL(route.request().url())
      if(url.origin==='https://station.test'){
        if(url.pathname==='/workspace.html'){
          const csp=current?policy.replace("'wasm-unsafe-eval'","'wasm-unsafe-eval' 'nonce-"+current+"'"):policy
          return route.fulfill({contentType:'text/html',headers:{'Content-Security-Policy':csp},body:current?html.replace(tag,'nonce="'+current+'" '+tag):html})
        }
        if(url.pathname==='/cap-widget-config.js')return route.fulfill({contentType:'text/javascript',body:config})
      }
      return route.fulfill({status:204})
    })
    const runs=nonce=>page.evaluate(value=>new Promise((resolve,reject)=>{
      const frame=document.createElement('iframe')
      frame.sandbox='allow-scripts allow-same-origin'
      const timer=setTimeout(()=>reject(Error('srcdoc did not load')),3000)
      frame.onload=()=>{
        clearTimeout(timer)
        resolve(frame.contentDocument?.body?.dataset.active==='1')
        frame.remove()
      }
      frame.srcdoc='<body><script nonce="'+(value??window.CAP_SCRIPT_NONCE??'')+'">document.body.dataset.active="1"</script></body>'
      document.body.appendChild(frame)
    }),nonce)
    await page.goto('https://station.test/workspace.html')
    assert.equal(await runs(),false,'old policy must reproduce the failure')
    for(let i=0;i<2;i++){
      const previous=current
      current=randomBytes(18).toString('base64')
      await page.reload()
      assert.equal(await page.evaluate(()=>window.CAP_SCRIPT_NONCE),current)
      assert.equal(await runs(),true,'current authorization')
      assert.equal(await runs(''),false,'no authorization')
      if(previous)assert.equal(await runs(previous),false,'previous page authorization')
    }
    await page.close()
    console.log(file,'old policy reproduced, new config accepted, missing and stale nonces blocked')
  }
}finally{await browser.close()}
