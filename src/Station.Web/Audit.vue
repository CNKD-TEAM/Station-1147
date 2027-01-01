<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: FSL-1.1-MIT -->
<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { ArrowLeft, RefreshCw, Download, ShieldCheck, AlertTriangle, X, Search } from 'lucide-vue-next'
import { api, time } from './api'
interface Context { actor:string; role:string; name:string; central:boolean; workspace:string; permissions:string[]; servers:{id:string;name:string}[]; canHandle:boolean }
interface Entry {seq:number; at:string; server_name:string;actor_name:string;actor:string;operation:string;target:string;nickname:string;role:string;ip:string;reason:string;before_data:string;after_data:string}
interface Incident {code:string;subject:string;seen:string;occurrences:number;alert_key:string;occurrence:string;acknowledged_by:string;acknowledged_at:string;category:string}
const names:Record<string,string>={
  'fleet.create':'中心代建逻辑服','fleet.transfer':'移交空间','fleet.receive':'接收逻辑服','fleet.remove':'移入回收站',
  'fleet.detach':'移除接入','fleet.restore':'恢复逻辑服','fleet.grant':'调整运维授权','fleet.team.save':'保存运维组',
  'fleet.team.delete':'删除运维组','fleet.lock':'中心锁定','fleet.unlock':'解除锁定','fleet.appeal':'申请复核',
  'fleet.review':'处理复核','fleet.pause':'暂停自动重启','fleet.resume':'恢复自动重启','fleet.start':'启动游戏',
  'fleet.stop':'停止游戏','fleet.restart':'安全重启','fleet.sync':'重新同步策略','fleet.sync.confirmed':'收到策略回执',
  'fleet.maintain':'停服维护','fleet.end':'结束维护','fleet.reset':'解除故障','proposal.claim':'领取提案',
  'proposal.release':'释放提案','appeal.close':'申诉裁决','appeal.intake':'代录申诉',
  'warning.create':'下发警告','warning.revoke':'撤销警告','warning.reset':'清空警告计数','ban.create':'登记封禁',
  'ban.revoke':'解除封禁','ban.auto':'自动封禁','ban.group.create':'组封禁','rule.trigger':'触发处置',
  'game.warning.result':'警告提示回执','game.warning.request':'警告提示请求','game.kick.request':'发起踢出','game.kick.result':'踢出回执',
  'audit.export':'导出审计','access.denied':'权限拒绝','audit.integrity.failed':'归档核验失败','identity.member.save':'更新身份组与头衔',
  'workspace.group.update':'调整管理组','workspace.server.rename':'修改服名','proposal.approve':'批准全局封禁',
  'alert.acknowledge':'确认告警','alert.reopen':'重新打开告警','node.credential.rotate':'轮换节点凭据',
  'rule.create':'添加规则','rule.edit':'编辑规则','rule.delete':'删除规则','automation.setting':'调整自动处置'
}
const alerts:Record<string,string>={ban_activity:'批量封禁',login_failures:'连续登录失败',access_denied:'权限拒绝激增',audit_integrity:'归档核验异常'}
const query=new URLSearchParams(location.search)
const ctx=ref<Context>(),err=ref(''),done=ref(''),loading=ref(false),exporting=ref(false)
const selected=ref<Entry>(),dialog=ref<HTMLDialogElement>(),entries=ref<Entry[]>([]),next=ref<number>()
const incidents=ref<Incident[]>([]), mode=ref('log'),ack=ref('')
const filters=reactive({server:query.get('server')||'',actor:'',player:'',kind:'',seq:query.get('seq')||'',from:'',to:''})
const member=computed(()=>ctx.value?.role==='member')
const allows=(key:string)=>!!ctx.value?.permissions.includes(key)
const canExport=computed(()=>allows('audit.export')&&!!filters.server)
const base='/workspace/admin/'
let version=0
function params(){
  const p=new URLSearchParams()
  for(const [key,value] of Object.entries(filters)){
    if(value.trim())p.set(key,['from','to'].includes(key)?new Date(value).toISOString():value.trim())
  }
  if(filters.from&&filters.to&&filters.from>=filters.to)throw new Error('开始时间须早于结束时间')
  return p
}
function reset(){
  Object.assign(filters,{actor:'',player:'',kind:'',seq:'',from:'',to:'',server:member.value?ctx.value?.servers[0]?.id||'':''})
  load()
}
async function init(){
  try{
    ctx.value=await api<Context>(base+'v2/audit-context')
    if(member.value&&!filters.server)filters.server=ctx.value.servers[0]?.id||''
    await load()
  }catch(e){err.value=(e as Error).message}
}
async function load(append=false){
  const v=++version
  err.value=done.value='';loading.value=true
  if(!append){entries.value=[];next.value=undefined}
  try{
    const p=params()
    if(append&&next.value)p.set('before',String(next.value))
    const [logs,items]=await Promise.all([
      api<{rows:Entry[],next:number}>(base+'audit?'+p),
      api<Incident[]>(base+'alerts')
    ])
    if(v!==version)return
    entries.value.push(...logs.rows);next.value=logs.next
    incidents.value=items.filter(i=>i.category==='security')
    if(query.has('seq')&&filters.seq&&entries.value.length===1)open(entries.value[0])
  }catch(e){if(v===version)err.value=(e as Error).message}
  finally{if(v===version)loading.value=false}
}
async function change(i:Incident){
  if(ack.value)return
  ack.value=i.alert_key
  try{
    await api(base+'alerts/'+i.alert_key+'/acknowledgment',{occurrence:i.occurrence,action:i.acknowledged_at?'reopen':'acknowledge'})
    await load()
  }catch(e){err.value=(e as Error).message}finally{ack.value=''}
}
function open(row:Entry){selected.value=row;dialog.value?.showModal()}
function pretty(raw:string){try{return JSON.stringify(JSON.parse(raw),null,2)||'—'}catch{return raw||'—'}}
function subject(r:Entry){return [r.nickname,r.target?.replace(/@classified$/,'')].filter(Boolean).join(' · ')||'—'}
function save(blob:Blob,name:string){
  const link=document.createElement('a');link.href=URL.createObjectURL(blob);link.download=name;link.click()
  setTimeout(()=>URL.revokeObjectURL(link.href),10000)
}
async function download(){
  if(!canExport.value||exporting.value)return
  exporting.value=true;err.value=done.value=''
  try{
    const p=params()
    const response=await fetch(base+'audit/export?'+p,{headers:{'X-Station-Workspace':'1'},cache:'no-store'})
    if(!response.ok)throw new Error((await response.json().catch(()=>null))?.error||'导出失败，请核对权限和筛选范围')
    const data=await response.arrayBuffer()
    const sha=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',data)),b=>b.toString(16).padStart(2,'0')).join('').toUpperCase()
    if(sha!==response.headers.get('X-Content-SHA256'))throw new Error('校验失败，已阻止保存')
    save(new Blob([data],{type:'application/json'}),'audit-'+p.get('server')+'-'+sha+'.json')
    done.value='已核对导出文件 · SHA-256 '+sha
  }catch(e){err.value=(e as Error).message}finally{exporting.value=false}
}
onMounted(init)
</script>
<template>
  <div class="audit-page">
    <div class="row heading">
      <a class="back" :href="allows('live.read')?'/v2/index.html#/live':'/workspace.html'"><ArrowLeft/>{{allows('live.read')?'实时玩家':'工作台'}}</a>
      <h1>审计日志</h1>
      <span v-if="ctx" class="dim">{{ctx.workspace}} · {{ctx.name}}</span>
      <button :disabled="loading" @click="ctx?load():init()"><RefreshCw/>刷新</button>
    </div>
    <div class="alert" role="alert" v-if="err">{{err}}</div>
    <div v-if="done" class="alert success" role="status">{{done}}</div>
    <template v-if="ctx">
      <div class="row modes">
        <button :class="{primary:mode==='log'}" @click="mode='log'"><ShieldCheck/>管理操作</button>
        <button :class="{primary:mode==='alerts'}" @click="mode='alerts'"><AlertTriangle/>安全告警 · {{incidents.filter(i=>!i.acknowledged_at).length}}</button>
      </div>
      <section v-if="mode==='log'" class="card">
        <form class="audit-grid" @submit.prevent="load()" @input="next=undefined">
          <label>逻辑服<select v-model="filters.server" required v-if="member">
            <option v-for="s in ctx.servers" :key="s.id" :value="s.id">{{s.name}}</option>
          </select><select v-else v-model="filters.server">
            <option value="">全部授权范围</option><option v-for="s in ctx.servers" :key="s.id" :value="s.id">{{s.name}}</option>
          </select></label>
          <label>操作人<input v-model="filters.actor" placeholder="名称或账号 ID"></label>
          <label>目标<input id="audit-player" v-model="filters.player" placeholder="UID 或对象 ID"></label>
          <label>操作类型<input v-model="filters.kind" list="ops" placeholder="全部类型或事件代码">
            <datalist id="ops"><option v-for="(name,key) in names" :key="key" :value="key">{{name}}</option></datalist>
          </label>
          <label>开始时间<input type="datetime-local" v-model="filters.from"></label>
          <label>结束时间<input type="datetime-local" v-model="filters.to"></label>
          <label>审计编号<input v-model="filters.seq" inputmode="numeric" placeholder="精确定位"></label>
          <div class="row"><button :disabled="loading"><Search/>查询</button><button type="button" class="plain" @click="reset">重置</button></div>
        </form>
        <div class="row audit-bar"><span>已加载 {{entries.length}} 条 · 仅追加</span>
          <template v-if="allows('audit.export')">
            <small v-if="!filters.server">选定逻辑服可导出</small>
            <button :disabled="!canExport||exporting" @click="download"><Download/>导出并校验</button>
          </template>
        </div>
        <div v-if="!entries.length" class="empty">{{loading?'正在读取…':'当前范围没有匹配记录'}}</div>
        <button v-for="r in entries" :key="r.seq" class="audit-line" @click="open(r)">
          <span>{{time(r.at)}}<small>#{{r.seq}}</small></span>
          <span>{{r.actor_name||r.actor}}<small>{{r.server_name||'管理空间'}}</small></span>
          <span>{{names[r.operation]||r.operation}}<small v-if="names[r.operation]">{{r.operation}}</small></span>
          <span>{{subject(r)}}</span><span>详情</span>
        </button>
        <button class="more" v-if="next" :disabled="loading" @click="load(true)">加载更多</button>
      </section>
      <section v-else class="card alert-list">
        <h2>授权范围内的安全告警</h2>
        <p v-if="!incidents.length">暂无安全告警</p>
        <article v-for="i in incidents" :key="i.alert_key">
          <b>{{alerts[i.code]||i.code}} · {{i.subject}}</b>
          <p>{{i.occurrences}} 次 · 最近发生于 {{time(i.seen)}}</p>
          <p>{{i.acknowledged_at?'已确认 · '+i.acknowledged_by:'待处理'}}</p>
          <button v-if="ctx.canHandle" :disabled="!!ack" @click="change(i)">{{i.acknowledged_at?'重新打开':'确认告警'}}</button>
        </article>
      </section>
    </template>
    <dialog ref="dialog" aria-labelledby="audit-title">
      <template v-if="selected">
        <div class="row"><h2 id="audit-title">审计 #{{selected.seq}}</h2><button autofocus class="plain" aria-label="关闭" @click="dialog?.close()"><X/></button></div>
        <p>{{time(selected.at)}} · {{selected.server_name||'管理空间'}}</p>
        <b>{{names[selected.operation]||selected.operation}} · {{subject(selected)}}</b>
        <p>{{selected.actor_name||selected.role}} · {{selected.actor}} · {{selected.ip||'来源未记录'}}</p>
        <p v-if="selected.reason">{{selected.reason}}</p>
        <h3>操作前</h3><pre>{{pretty(selected.before_data)}}</pre>
        <h3>操作后</h3><pre>{{pretty(selected.after_data)}}</pre>
      </template>
    </dialog>
  </div>
</template>
