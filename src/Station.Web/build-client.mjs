// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
// Run npm run build:client -- <new-directory>. Both clients use the same URL paths.
import { readFile, writeFile, mkdir, readdir, lstat } from 'node:fs/promises'
import { dirname, resolve, relative, isAbsolute } from 'node:path'
import { fileURLToPath } from 'node:url'
import { createHash } from 'node:crypto'

const root=fileURLToPath(new URL('../Station.Center/wwwroot/',import.meta.url))
const routes=['workspace.html','v2/index.html','v2/fleet.html','v2/audit.html','appeal.html','client-update.html']
const sha=bytes=>createHash('sha256').update(bytes).digest('hex')
const inside=(parent,child)=>{
  const sub=relative(parent,child)
  return !isAbsolute(sub)&&!sub.startsWith('..')
}
const origin='https://station.invalid'
function asset(ref,base){
  const url=new URL(ref,origin+'/'+base)
  if(url.origin!==origin || /^(?:[a-z]+:|\/\/)/i.test(ref.trim()))throw Error('Expected local resource in '+base+': '+ref)
  const path=url.pathname.slice(1)
  if(!/^(?:(?:v2\/assets|features|vendor\/cap)\/)?[\w.-]+\.(?:css|js|svg|woff2?|png|wasm)$/.test(path))
    throw Error('Unexpected resource in '+base+': '+ref)
  return path
}

async function collect(){
  const paths=new Set([...routes,'vendor/cap/LICENSE-Cap.txt','vendor/cap/LICENSE-pako.txt'])
  // The captcha widget loads these outside the HTML dependency graph.
  const config=await readFile(resolve(root,'cap-widget-config.js'),'utf8')
  for(const match of config.matchAll(/new URL\(['"]([^'"]+)['"]/g))paths.add(asset(match[1],'cap-widget-config.js'))
  // Vite emits hashed JS chunks which may be imported by other modules.
  for(const name of await readdir(resolve(root,'v2/assets'))){
    if(/\.(?:js|css|svg|woff2?|png)$/.test(name))paths.add(asset('/v2/assets/'+name,'v2/index.html'))
  }
  const records=[]
  for(const path of paths){
    const file=resolve(root,path)
    if(!(await lstat(file)).isFile())throw Error('Missing regular file '+path)
    const bytes=await readFile(file)
    if(!bytes.length)throw Error('Empty resource '+path)
    if(path.endsWith('.html')){
      for(const tag of bytes.toString().matchAll(/<(script|link|img)\b[^>]*>/gi)){
        const ref=tag[0].match(/\b(?:src|href)\s*=\s*["']([^"']+)["']/i)
        if(ref)paths.add(asset(ref[1],path))
      }
    }else if(path.endsWith('.css')){
      for(const ref of bytes.toString().matchAll(/(?:url\(\s*|@import\s+)["']?([^"')\s]+)/gi)){
        if(!ref[1].startsWith('data:')&&!ref[1].startsWith('#'))paths.add(asset(ref[1],path))
      }
    }else if(path.startsWith('v2/')&&path.endsWith('.js')){
      for(const ref of bytes.toString().matchAll(/\b(?:from\s*|import\s*\(?\s*)["']([^"']+\.js)["']/g)){
        paths.add(asset(ref[1],path))
      }
    }
    records.push({path,bytes})
  }
  return records.sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0)
}

const [destination]=process.argv.slice(2)
if(!destination)throw Error('Specify a new directory outside wwwroot for the client resources')
const out=resolve(destination)
if(inside(root,out))throw Error('Client resources must stay outside wwwroot')
const records=await collect()
const files=records.map(({path,bytes})=>({path,size:bytes.length,sha256:sha(bytes)}))
const manifest={schema:1,entry:'/workspace.html',routes:routes.map(p=>'/'+p),files}
const version=sha(JSON.stringify(manifest))
await mkdir(out) // Never merge this build with stale chunks or unrelated files.
for(const {path,bytes} of records){
  const file=resolve(out,path)
  await mkdir(dirname(file),{recursive:true})
  await writeFile(file,bytes,{flag:'wx'})
}
for(const file of files){
  if(sha(await readFile(resolve(out,file.path)))!==file.sha256)throw Error('Copy failed for '+file.path)
}
// A partial build cannot be mistaken for a finished bundle.
await writeFile(resolve(out,'client-manifest.json'),JSON.stringify({...manifest,version},null,2)+'\n',{flag:'wx'})
console.log('Station client resources',version,files.length,'files')
