// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Generate the same navigation metadata and typed view models for both native compilers.
// Only the page catalogue, labels and vector geometry come from the web build.
import {readFile,writeFile,mkdir} from 'node:fs/promises'
import {resolve} from 'node:path'
import {fileURLToPath} from 'node:url'
import assert from 'node:assert/strict'
const src=fileURLToPath(new URL('../',import.meta.url))
const java=resolve(src,'Station.Player.Android')
const portal=await readFile(resolve(src,'Station.Center/wwwroot/portal.js'),'utf8')
const entries=part=>Object.fromEntries([...part.matchAll(/(\w+):'([^']+)'/g)].map(m=>[m[1],m[2]]))
const labels=entries(portal.split('const labels=')[1].split(';')[0])
const paths=entries(portal.split('const paths=')[1].split('};')[0])
const screens=Object.fromEntries([...portal.split('const screens =')[1].split('};')[0].matchAll(/(\w+):\['([^']+)','([^']*)'\]/g)].map(m=>[m[1],[m[2],m[3]]]))
const groups=[...portal.split('const groups=')[1].split('];')[0].matchAll(/\['([^']+)',\[([^\]]+)\]\]/g)]
const rows=groups.flatMap(m=>[...m[2].matchAll(/'(\w+)'/g)].map(([,key])=>[m[1],key,labels[key]||screens[key]?.[0],screens[key]?.[1]||'',paths[key]]))
assert.equal(rows.length,32)
assert.equal(new Set(rows.map(r=>r[1])).size,rows.length)
assert.ok(rows.every(r=>r[2]&&r[4]))
const destination=resolve(process.argv[2])
await mkdir(destination,{recursive:true})
const workspace=await readFile(resolve(src,'Station.Center/wwwroot/workspace.js'),'utf8')
const perms=[...workspace.split('const permissionLabels={')[1].split('};')[0].matchAll(/'([\w.]+)'\s*:\s*'([^']+)'/g)]
assert.ok(perms.length>10)
const data='final class PortalData {\n    public static V permissions=new V()'+perms.map(([,k,v])=>'.put("'+k+'","'+v+'")').join('')+';\n    public static String[][] pages=new String[][]{\n'+rows.map(row=>'        new String[]{'+row.map(x=>JSON.stringify(x)).join(',')+'}').join(',\n')+'\n    };\n}\n'
const j='package com.station1147.player;\n\n// Generated from portal.js by native-model.mjs\n'+data
const output=resolve(java,'PortalData.java')
if(process.argv.includes('--generate'))await writeFile(output,j)
else assert.equal((await readFile(output,'utf8')).replaceAll('\r\n','\n').replace(/^\/\/ SPDX-.*\n/gm,''),j,'Regenerate the navigation catalogue')
const drawable=resolve(destination,'res/drawable')
await mkdir(drawable,{recursive:true})
for(const [,key,,,path] of rows){
    assert.match(path,/^[MLHVAQCSTZmlhvaqcstz .,0-9-]+$/)
    await writeFile(resolve(drawable,'nav_'+key.toLowerCase()+'.xml'),'<vector xmlns:android="http://schemas.android.com/apk/res/android" android:width="24dp" android:height="24dp" android:viewportWidth="24" android:viewportHeight="24"><path android:strokeColor="#ff000000" android:strokeWidth="1.75" android:strokeLineCap="round" android:strokeLineJoin="round" android:pathData="'+path+'"/></vector>')
}
// The cross-platform part only uses model construction, typed callbacks and loops.
// Translate syntax outside string literals. Network, storage, windows and widgets stay native.
const source=await readFile(resolve(java,'NativeDesk.java'),'utf8')
function convert(segment){
 return segment.replace(/^package [^;]+;|^import [^;]+;/gm,'')
  .replace(/for\s*\((String(?:\[\])?|V|Block)\s+(\w+)\s*:/g,'foreach ($1 $2 in ')
  .replace(/\bfinal class /g,'sealed class ').replace(/\bboolean\b/g,'bool')
  .replace(/\bRunnable\b/g,'Action').replace(/\bArrayList</g,'JList<')
  .replace(/\b(base|params|out|event|ref|checked|lock|operator|internal|explicit|is|fixed|namespace|switch|implicit|delegate)\b(?!\[\])/g,'@$1')
  .replace(/\bObject\.\.\./g,'params object[]').replace(/\bString\.\.\./g,'params string[]')
  .replace(/\.length\b/g,'.Length').replace(/\.trim\(/g,'.Trim(').replace(/\.equals\(/g,'.Equals(')
  .replace(/\.startsWith\(/g,'.StartsWith(').replace(/\.substring\(/g,'.Substring(')
  .replace(/\.replace\(/g,'.Replace(').replace(/\.run\(/g,'.Invoke(').replace(/\.accept\(/g,'.Invoke(')
  .replace(/\bObject\b/g,'object').replace(/->/g,'=>')
}
const body=source.replace(/interface Done \{ void accept\(V value\); \}/,'')
 .split(/("(?:\\.|[^"\\])*"|\/\/[^\n]*)/).map((s,i)=>i%2?s:convert(s)).join('')
await writeFile(resolve(destination,'NativeDesk.cs'),'using System;\nusing System.Collections.Generic;\ndelegate void Done(V value);\nsealed class JList<T>:List<T>{public int size()=>Count;public void add(T v)=>Add(v);public void clear()=>Clear();public T remove(int i){T v=this[i];RemoveAt(i);return v;}}\n'+convert(data)+body)
console.log('Native catalogue:',groups.length,'groups /',rows.length,'pages')
