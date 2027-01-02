// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
// Local source-export checks. Reports only path and rule, never the matched material.
const fs=require('node:fs'),path=require('node:path'),{spawnSync}=require('node:child_process');
const root=path.resolve(__dirname,'..'), findings=[],files=[],blocked=[];
const tests=[
 ['private-key',/-----BEGIN (?:RSA |EC |OPENSSH |DSA |ENCRYPTED )?PRIVATE KEY-----/],
 ['access-token',/\b(?:gh[pousr]_[A-Za-z0-9]{32,}|github_pat_[A-Za-z0-9_]{40,}|AKIA[A-Z0-9]{16}|sk-(?!test-)[\w-]{30,})\b/],
 ['inline-credential',/(?<![\w-])(?:password|api[_-]?key|access[_-]?token|node[_-]?token|smtp[_-]?password|encryptionkey|clientsecret)["']?\s*[:=]\s*['"][a-zA-Z0-9/+_-]{15,}={0,2}['"]/i],
 ['url-credential',/\b(?:https?|postgres(?:ql)?):\/\/[^/\s"']+:[^/@\s"']+@/i]
];
function walk(p){
 const abs=path.join(root,p);
 const st=fs.lstatSync(abs);
 if(st.isSymbolicLink()){blocked.push(p);return;}
 if(st.isDirectory()){
   if(p==='tests/android/target')return;
   if(/(^|\/)(?:bin|obj|node_modules|__pycache__|secrets|\.git|\.vs|Backups)$|^src\/Station\.Center\/wwwroot\/v2$/i.test(p))return;
   for(const name of fs.readdirSync(abs))walk(p+'/'+name);
   return;
 }
 if(/^src\/Station\.Center\/wwwroot\/(?:apple-touch-icon|preview\/(?:live|bans|fleet))\.png$/.test(p)||p==='src/Station.Player.Android/res/drawable-xxxhdpi/cnkd.png'){
   if(st.size>2*1024*1024||!fs.readFileSync(abs).subarray(0,8).equals(Buffer.from('89504e470d0a1a0a','hex')))blocked.push(p);
   else files.push(p);
   return;
 }
 if(p==='src/Station.Center/wwwroot/favicon.ico'||p==='src/Station.Workbench.Windows/CNKD.ico'){
   if(st.size>1024*1024||!fs.readFileSync(abs).subarray(0,4).equals(Buffer.from('00000100','hex')))blocked.push(p);
   else files.push(p);
   return;
 }
 if(!/\.(?:js|cjs|mjs|ts|vue|css|html|cs|csproj|ps1|py|java|xml|manifest|svg|json|sql|md|sh|gitignore)$/.test(p)&&!/^src\/Station.Center\/wwwroot\/vendor\/cap\/(?:(?:LICENSE-.+|Apache-2\.0)\.txt|[\w-]+\.wasm)$/.test(p)||/(?:^|\/)(?:appsettings.*\.json|server\.json|secrets\.json)$/i.test(p)){blocked.push(p);return;}
 files.push(p);
 if(p.endsWith('.wasm'))return;
 const data=fs.readFileSync(abs,'utf8');
 for(const [check,pattern] of tests)if(pattern.test(data))findings.push({p,check});
 if(/\.(?:js|mjs|cjs)$/.test(p)&&spawnSync(process.execPath,['--check',abs],{windowsHide:true}).status!==0)findings.push({p,check:'javascript-syntax'});
 if(p.endsWith('.json'))try{JSON.parse(data.replace(/^\uFEFF/,''));}catch{findings.push({p,check:'json'});}
}
for(const name of ['src','tests','.gitignore',...fs.readdirSync(root).filter(n=>/\.ps1$/.test(n))])walk(name);
console.log(JSON.stringify({checked:files.length,blocked,findings},null,2));
if(findings.length)process.exitCode=1;
if(process.argv[2]&&!findings.length)fs.writeFileSync(process.argv[2],files.join('\n')+'\n');
