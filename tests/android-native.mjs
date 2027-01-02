// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Run with a JDK, optionally passing the signed Android APK as the first argument.
import assert from 'node:assert/strict'
import {readdir,readFile} from 'node:fs/promises'
import {execFileSync} from 'node:child_process'

const source=new URL('../src/Station.Player.Android/',import.meta.url)
const read=path=>readFile(new URL(path,source),'utf8')
const files=(await readdir(source)).filter(name=>name.endsWith('.java'))
const android=(await Promise.all(files.map(read))).join('\n')
const manifest=await read('AndroidManifest.xml')
const activity=await read('PlayerActivity.java')
const api=await read('StationApi.java')
const version=manifest.match(/android:versionName="(.+?)"/)[1]
assert.match(manifest,/\.LocalActivity"/)
assert.doesNotMatch(manifest,/android:usesCleartextTraffic="true"/)
assert.match(manifest,/android\.intent\.category\.BROWSABLE/)
assert.match(manifest,/android:launchMode="singleTask"/)
assert.match(manifest,/android:scheme="station1147" android:host="verification" android:path="\/return"/)
assert.match(await read('LocalActivity.java'),/extends PlayerActivity/)
assert.doesNotMatch(android,/WebView|\.loadDataWithBaseURL\(/)
assert.doesNotMatch(android,/\.loadUrl\(|addJavascriptInterface|workspace\.html|\/v2\/#|\.evaluateJavascript\(/)
assert.doesNotMatch(activity,/android\.webkit\.|ACTION_VIEW/)
assert.match(activity,/new ScrollView\(this\)/)
const native=await read('NativeDesk.java')
for(const rule of ['v2/live','v2/players?','archiveScope(','player-directory','player-archive?','server=','v2/fleet','/api/appeals','title.set'])assert.ok(native.includes(rule),rule)
assert.doesNotMatch(native,/player-archive\?game=classified/)
assert.match(api,/setInstanceFollowRedirects\(false\)/)
assert.match(api,/getCookie\(SITE/)
assert.match(api,/throw new Expired\(\)/)
const cap=await read('BrowserVerification.java')
const page=await read('../Station.Center/wwwroot/native-verify.html')
assert.ok(page.includes('href="station1147://verification/return" hidden'))
for(const rule of ['station1147://verification/return','SecureRandom','SHA-256','.fragment(challenge)','Intent.ACTION_VIEW'])assert.ok(cap.includes(rule),rule)
for(const route of ['/workspace/native/status','/workspace/native/login'])assert.ok(activity.includes(route))
if(process.argv[2]){
    const listing=execFileSync('jar',['tf',process.argv[2]],{encoding:'utf8'}).split(/\r?\n/)
    assert.ok(listing.includes('classes.dex')&&listing.includes('AndroidManifest.xml'))
    assert.deepEqual(listing.filter(name=>/^assets\/|\.(html|js|css|wasm)$/i.test(name)),[])
}
console.log('PASS Android',version,'native launcher, roster, navigation, Cap isolation and package checks')
