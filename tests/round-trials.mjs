// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
// Usage: node tests/round-trials.mjs trials.json. Without a file only the calculator is tested.
import assert from 'node:assert/strict'
import {readFile} from 'node:fs/promises'

const modes=['baseline','direct','managed']
function stats(sample){
  if(!sample.length)return {median:null,slowest:null}
  const s=sample.slice().sort((a,b)=>a-b)
  const mid=Math.floor(s.length/2)
  return {median:(s[mid]+s[Math.floor((s.length-1)/2)])/2,slowest:s.at(-1)}
}
function summarize(rows){
  const ids=new Set()
  const sets=Object.fromEntries(modes.map(m=>[m,{blackout:[],ready:[],crashes:[],manual:[],missing:[]}]))
  for(const r of rows){
    assert.ok(modes.includes(r.mode),'mode')
    assert.ok(typeof r.trial==='string'&&r.trial.trim()&&!ids.has(r.trial),'unique trial id')
    ids.add(r.trial)
    const group=sets[r.mode]
    if(r.crashed===true)group.crashes.push(r.trial)
    if(r.manual===true)group.manual.push(r.trial)
    if(r.crashed||r.manual)continue
    // Two players share a round, so use the median of the two readings, not two rounds.
    if(r.crashed!==false||r.manual!==false||!Array.isArray(r.video)||r.video.length!==2||
        !r.video.every(v=>v&&[v.zero,v.blackEnd,v.ready].every(t=>Number.isFinite(t)&&t>=0)&&
        v.zero<=v.blackEnd&&v.blackEnd<=v.ready)){
      group.missing.push(r.trial)
      continue
    }
    for(const field of ['blackEnd','ready']){
      const readings=r.video.map(v=>v[field]-v.zero)
      group[field==='ready'?'ready':'blackout'].push(stats(readings).median)
    }
  }
  const baseline=stats(sets.baseline.blackout).median
  return modes.map(mode=>{
    const group=sets[mode],valid=group.blackout.length
    const blackoutMs=stats(group.blackout),readyMs=stats(group.ready)
    const differenceMs=valid>=10&&sets.baseline.blackout.length>=10?blackoutMs.median-baseline:null
    return {mode,valid,blackoutMs,readyMs,differenceMs,
      crashes:group.crashes,manualRejoins:group.manual,missing:group.missing,
      hold:valid<10||group.manual.length>0||group.crashes.length>0||group.missing.length>0}
  })
}
if(process.argv[2]){
  const entries=JSON.parse((await readFile(process.argv[2],'utf8')).replace(/^\uFEFF/,''))
  assert.ok(Array.isArray(entries))
  const report=summarize(entries)
  console.log(JSON.stringify(report,null,2))
  if(report.some(r=>r.hold))process.exitCode=2
}else{
  const inputs=modes.flatMap((mode,index)=>Array.from({length:10},(_,i)=>({
    trial:mode+i,mode,crashed:false,manual:false,video:[0,200].map(ms=>({
      zero:15000,blackEnd:18000+i*100+index*2100+ms,ready:26000+ms
    }))
  })))
  const report=summarize([...inputs,{trial:'r1',mode:'managed',manual:true},{trial:'r2',mode:'direct',crashed:true},
    {trial:'r3',mode:'baseline',video:[{}],manual:false,crashed:false}])
  assert.deepEqual(report[0].blackoutMs,{median:3550,slowest:4000})
  assert.equal(report[1].differenceMs,2100)
  assert.equal(report[2].readyMs.median,11100)
  assert.ok(report.every(r=>r.valid===10&&r.hold))
  assert.deepEqual(report[2].manualRejoins,['r1'])
  assert.deepEqual(report[1].crashes,['r2'])
  assert.deepEqual(report[0].missing,['r3'])
  assert.equal(summarize(inputs.slice(1))[1].differenceMs,null)
  assert.throws(()=>summarize([inputs[0],inputs[0]]))
  console.log('PASS: simulated timing calculation only. No player or game was involved.')
}
