// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Run after npm run build:client. Provide the directory that contains client-manifest.json.
import {createHash} from 'node:crypto'
import assert from 'node:assert/strict'
import {readFile,readdir} from 'node:fs/promises'
import {join,resolve} from 'node:path'
import {fileURLToPath} from 'node:url'

const hash=bytes=>createHash('sha256').update(bytes).digest('hex')
const www=fileURLToPath(new URL('../src/Station.Center/wwwroot/',import.meta.url))
assert.ok(process.argv[2],'Pass the client bundle directory')
const root=resolve(process.argv[2])
// A mismatch here would offer an installed client its own version or build broken download URLs.
const releases=await readFile(new URL('../src/Station.Center/ClientReleases.cs',import.meta.url),'utf8')
const tag=releases.match(/const string Tag = "(D\.\d+\.\d+(?:\.\d+)?)"/)?.[1]
assert.ok(tag,'release tag')
const installed=tag.slice(2)+(tag.split('.').length===3?'.0':'')
assert.ok(releases.includes('const string Version = "'+installed+'"'))
const updateScript=await readFile(join(root,'client-update.js'),'utf8')
assert.ok(updateScript.includes("const installed='"+installed+"'"),'client-update.js must match '+tag)
const workspace=await readFile(join(root,'workspace.html'),'utf8')
assert.equal(workspace.match(/class="edition-line">[^<]*?(D\.[\d.]+)</)?.[1],tag,'Workspace release label')
for(const page of ['workspace.html','client-update.html','downloads/index.html']){
  const html=await readFile(join(www,page),'utf8')
  assert.ok(html.includes('src="/client-update.js?v='+installed+'"'),page+' update script version must match '+tag)
}
const config=await readFile(new URL('../src/Station.Player.Android/AndroidManifest.xml',import.meta.url),'utf8')
const androidTag=releases.match(/const string AndroidTag = "(D\.\d+\.\d+\.\d+)"/)?.[1]
assert.ok(androidTag&&config.includes('android:versionName="'+androidTag+'"'))
assert.ok(releases.includes('const string AndroidVersion = "'+androidTag.slice(2)+'"'))
assert.ok(config.includes('android.permission.REQUEST_INSTALL_PACKAGES'))
assert.match(config,/<provider[^>]*android:exported="false"[^>]*android:grantUriPermissions="true"/)
// Both native clients open the center verification page in the system browser.
const login=await readFile(join(root,'workspace.js'),'utf8')
const android=await readFile(new URL('../src/Station.Player.Android/BrowserVerification.java',import.meta.url),'utf8')
assert.ok(android.includes('"/native-verify.html"'))
const windows=await readFile(new URL('../src/Station.Workbench.Windows/LocalClient.cs',import.meta.url),'utf8')
assert.ok(windows.includes('/native-verify.html?app=windows'))
assert.ok(windows.includes(tag))
assert.doesNotMatch(windows,/WebView2|NavigateToString/)
const builder=await readFile(new URL('../Build-AdminClients.ps1',import.meta.url),'utf8')
const catalog=await readFile(join(www,'downloads/index.html'),'utf8')
for(const suffix of ['Windows.exe','Android.apk']){
  const name='Station-1147-'+(suffix==='Android.apk'?androidTag:tag)+'-'+suffix
  assert.ok(builder.includes(name)&&catalog.includes('/downloads/'+name),name)
}
const {version,...manifest}=JSON.parse(await readFile(join(root,'client-manifest.json'),'utf8'))
assert.equal(hash(JSON.stringify(manifest)),version)
assert.equal(manifest.schema,1)
assert.equal(manifest.entry,'/workspace.html')
assert.deepEqual(manifest.routes,['/workspace.html','/v2/index.html','/v2/fleet.html','/v2/audit.html','/appeal.html','/client-update.html'])
const paths=new Set(manifest.files.map(file=>file.path))
assert.equal(paths.size,manifest.files.length)
const found=(await readdir(root,{recursive:true,withFileTypes:true}))
  .filter(item=>item.isFile()).map(item=>join(item.parentPath,item.name))
assert.deepEqual(found.sort(),[...paths,'client-manifest.json'].map(name=>join(root,name)).sort())
for(const name of [...manifest.routes.map(r=>r.slice(1)),'features/title-list.js','features/title-list.css',
  'vendor/cap/cap.min.js','vendor/cap/cap_wasm_bg.wasm','vendor/cap/hashwx.wasm','vendor/cap/pako_inflate.min.js']){
  assert.ok(paths.has(name),name)
}
for(const {path,size,sha256} of manifest.files){
  assert.match(path,/^(?:(?:v2(?:\/assets)?|features|vendor\/cap)\/)?[\w.-]+\.(?:js|css|html|wasm|svg|png|woff2?|txt)$/)
  const content=await readFile(join(root,path))
  assert.equal(content.length,size,path)
  assert.equal(hash(content),sha256,path)
  assert.equal(hash(await readFile(join(www,path))),sha256,'Source has changed since packaging '+path)
}
console.log('PASS: local client bundle matches the current web build,',paths.size,'resources')
