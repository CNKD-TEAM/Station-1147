// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
import {readFileSync} from 'node:fs'
import {runInNewContext} from 'node:vm'
import assert from 'node:assert/strict'

const source=readFileSync(new URL('../src/Station.Center/wwwroot/features/live.js',import.meta.url),'utf8')
const nodes={onlineServer:{value:'offline'},onlineBroadcastText:{value:''},onlineBroadcast:{reset(){}},onlineArchive:{open:false},onlinePenalty:{open:false}}
const make=(id,plugin_online,online)=>({id,name:id,game_kind:'classified',plugin_online,online})
const servers=[make('offline',false,false),make('node',false,true),make('ready',true,true)]
const view={servers}
const ctx={
    el:id=>nodes[id],value:id=>nodes[id].value,state:{active:'online',view},
    options(id,values){nodes[id].values=values; if(!values.some(([k])=>k===nodes[id].value))nodes[id].value=values[0]?.[0]||''},
    call:async path=>{assert.equal(path,'admin/overview');return {servers:[make('new',true,true),make('offline',true,true),make('ready',false,true)]}},
    cancelOnline(){}
}
runInNewContext(source.slice(0,source.indexOf('function renderPlayers()'))+';this.selection=live;',ctx)
ctx.preferAvailable(servers)
assert.equal(nodes.onlineServer.value,'ready')
assert.equal(nodes.onlineServer.values.map(x=>x[0]).join(','),'ready,node,offline')
nodes.onlineBroadcastText.value='draft'
nodes.onlineServer.value='offline'
ctx.preferAvailable(servers)
assert.equal(nodes.onlineServer.value,'offline')
nodes.onlineBroadcastText.value=''
ctx.selection.pinned='offline'
ctx.preferAvailable(servers)
assert.equal(nodes.onlineServer.value,'offline')
ctx.selection.pinned=null
ctx.preferAvailable(servers)
await ctx.availableOnFailure('ready',view)
assert.equal(nodes.onlineServer.value,'offline')
assert.ok(!nodes.onlineServer.values.some(([k])=>k==='new'))
ctx.preferAvailable([])
assert.equal(nodes.onlineServer.value,'')
console.log('PASS game readiness, explicit selection, draft protection and refreshed scope')
