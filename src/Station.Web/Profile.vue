<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: FSL-1.1-MIT -->
<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { Copy, Clock3, History, ShieldCheck } from 'lucide-vue-next'
import { api, time, type Row, type Snapshot, type Action } from './api'
import Archive from './Archive.vue'

interface Summary {
  summary: {nickname:string|null; warnings:number; bans:number; first_seen?:string; last_seen?:string}
  aliases:{nickname:string; last_seen:string}[]
  local:{id:string;name:string;warnings:number}[]
}
interface Entry {
  outcome?:string; action:string; seconds:number; rule_version:number; count_at_trigger:number; original:string; warned:string
  id?:string; server_id?:string
  server:string; node?:string; entered?:string; exited?:string; current:boolean; team?:string
  at:string; uid:string; nickname?:string; other?:string; other_name?:string; kind:string; state?:string
  operation:string; actor?:string; role:string; group_name?:string; group_number?:number
  rights:string[]; panel:boolean; reserved:boolean; title:string; custom:boolean; title_number?:number; acknowledged_at?:string
}
const props=defineProps<{server:string;uid:string;data:Snapshot;online:Row[];revision:number;offline:boolean}>()
const emit=defineEmits<{act:[target:{row:Row;action:Action}]}>()
const result=ref<Summary>(), problem=ref(''),copied=ref('')
const modified=ref(0),message=ref('')
function changed(kind:string){
  message.value=kind==='cooperation'?'已解除同一批合作组封禁。':kind==='warning'?'已撤销所选警告。已执行的处罚继续保留。':'已解除所选本服封禁。请核对其他仍有效的封禁。'
  modified.value++;load()
}
const tab=ref('summary'),rows=ref<Entry[]>([]),error=ref(''),busy=ref(false),more=ref(false)
const logView=ref('all')
const selected=ref(''),from=ref(''),until=ref('')
const can=(p:string)=>props.data.permissions.includes(p)
const tabs=computed(()=>[
  ['summary','概况'],['sessions','进出服'],['warning','警告'],['ban','封禁'],
  ...(can('rule.read')||can('rule.edit')?[['effects','自动处置']]:[]),
  ...(can('audit.read')?[['actions','管理操作'],['events','游戏动态']]:[]),
  ...(props.data.role==='owner'?[['titles','身份与头衔']]:[])
])
const url='/workspace/admin/v2/players/'+props.uid
const nickname=computed(()=>props.online[0]?.nickname||result.value?.summary.nickname||'昵称未记录')
const aliases=computed(()=>result.value?.aliases.filter(a=>a.nickname!==nickname.value)||[])
const records=computed(()=>['sessions','titles','events','actions','effects'].includes(tab.value))
const outcomes:Record<string,string>={
  invoked:'游戏已调用，效果待确认',target_left:'目标已离开',protected:'目标受保护',failed:'调用失败',
  panel_unavailable:'原生面板不可用',location_unavailable:'地点已失效',queued:'等待执行',pending:'等待处理',
  registered:'已登记',unknown:'未收到结果',expired:'已过期',player_unavailable:'玩家不可用',unsupported:'当前游戏版本不支持'
}
const words:Record<string,string>={
  native_ban:'游戏内封禁',join:'进入游戏',leave:'离开游戏',role:'角色变更',team:'阵营变更',admin:'管理状态',zone:'所在区域',
  invulnerable:'无敌状态',kill:'击杀',death:'死亡',on:'开启',off:'关闭',light:'轻收容区',heavy:'重收容区',entrance:'入口区',
  'warning.create':'下发警告','warning.revoke':'撤销警告','ban.create':'登记封禁','ban.revoke':'解除封禁',
  'game.kick.request':'发起踢出','game.warning.request':'发起警告提示','game.teleport.request':'发起玩家传送',
  'game.kick.result':'踢出回执','game.warning.result':'警告提示回执','game.teleport.result':'传送回执',
  'game.teleport_point.result':'地点传送回执','rule.trigger':'触发警告规则','ban.auto':'本服自动封禁','warning.reset':'清空警告计数',
  popup:'弹窗',broadcast:'广播',kick:'踢出',mute:'禁言',ban:'本服封禁',
  'game.teleport_point.request':'发起地点传送','identity.member.save':'更新身份与头衔'
}
function fmt(t?:string){return t?time(t):'未知'}
function lengthOf(r:Entry){
  if(!r.entered||(!r.current&&!r.exited))return '时长未知'
  const seconds=Math.floor(((r.exited?Date.parse(r.exited):Date.now())-Date.parse(r.entered))/1000)
  if(seconds<0)return '时长未知'
  return Math.floor(seconds/60)+' 分 '+seconds%60+' 秒'
}
function segments(r:Entry):{text:string;color?:string}[]{return JSON.parse(r.title)}
let generation=0,request=0
async function load(){
  const id=++request
  try{
    const res=await api<Summary>(url)
    if(id===request){result.value=res;problem.value=''}
  }catch(e){
    if(id===request){result.value=undefined;problem.value=(e as Error).message}
  }
}
async function history(append=false){
  const id=++generation
  if(!append){rows.value=[];more.value=false}
  if(!records.value)return
  busy.value=true;error.value=''
  try{
    const params=new URLSearchParams({section:tab.value,server:selected.value,offset:String(rows.value.length)})
    if(tab.value==='events')params.set('view',logView.value)
    if(tab.value==='sessions'){
      if(from.value&&until.value&&from.value>=until.value)throw new Error('开始时间须早于结束时间')
      if(from.value)params.set('from',new Date(from.value).toISOString())
      if(until.value)params.set('until',new Date(until.value).toISOString())
    }
    const res=await api<{rows:Entry[],more:boolean}>(url+'?'+params)
    if(id===generation){rows.value.push(...res.rows);more.value=res.more}
  }catch(e){if(id===generation)error.value=(e as Error).message}
  finally{if(id===generation)busy.value=false}
}
async function copy(){
  try{await navigator.clipboard.writeText(props.uid);copied.value='已复制'}catch{copied.value='请手动复制 UID'}
}
watch(tab,()=>{selected.value='';history()})
watch(()=>props.revision,()=>{load();history()})
onMounted(load)
</script>

<template>
  <div class="archive card">
    <div class="person">
      <span class="avatar">{{Array.from(nickname)[0]}}</span>
      <h2>{{nickname}} · UID {{uid}}</h2>
      <button class="plain" @click="copy"><Copy/>{{copied||'复制 UID'}}</button>
    </div>
    <div v-if="problem" class="alert" role="alert">{{problem}}<button @click="load">重试</button></div>
    <p v-else-if="!result">正在读取档案…</p>
    <template v-else>
      <div class="metrics">
        <div><small>当前连接</small><b>{{online.length?online.length+' 个在线':offline?'状态未知':'离线'}}</b></div>
        <div><small>有效警告</small><b>{{result.summary.warnings}} 条</b></div>
        <div><small>生效封禁</small><b :class="{danger:result.summary.bans}">{{result.summary.bans}} 条</b>
          <a v-if="can('penalty.read')" :href="'/workspace.html?page=bans&server='+encodeURIComponent(server)+'&restriction='+encodeURIComponent(uid)">核对限制</a>
        </div>
        <div><small>曾用昵称</small><b>{{aliases.length}} 个</b></div>
      </div>
      <div v-for="p in online" :key="p.server.id+p.session" class="connection row">
        <span class="badge">在线</span><b>{{p.server.name}}</b> {{p.location||'位置未上报'}}
        <small v-if="(p.isProtected&&!can('member.override'))||p.ambiguous||!p.server.connected">{{p.ambiguous?'多会话，无法直接操作':!p.server.connected?'节点离线':'管理保护'}}</small>
        <div v-else class="actions">
          <button v-if="can('warning.issue')" @click="emit('act',{row:p,action:'warning'})">警告</button>
          <button v-if="can('live.kick')" class="danger" @click="emit('act',{row:p,action:'kick'})">踢出</button>
          <button v-if="can('ban.issue')" class="danger" @click="emit('act',{row:p,action:'ban'})">封禁</button>
        </div>
      </div>
      <div class="tabs" aria-label="档案分区">
        <button v-for="[id,name] in tabs" :key="id" :aria-pressed="tab===id" @click="tab=id">{{name}}</button>
      </div>
      <template v-if="tab==='summary'">
        <div class="facts">
          <div><b><Clock3/>可查活动</b>
            <p>首次记录　{{fmt(result.summary.first_seen)}}</p>
            <p>最近记录　{{online.length?'当前在线':fmt(result.summary.last_seen)}}</p>
            <small>按现存记录统计，可能早于昵称留存时间。</small>
          </div>
          <div><b><History/>曾用昵称</b>
            <p v-for="a in aliases" :key="a.nickname">{{a.nickname}}<small>最后记录于 {{time(a.last_seen)}}</small></p>
            <p v-if="!aliases.length">未记录其他昵称</p>
            <small>升级前仅保留各服最后一次记录的昵称。</small>
          </div>
          <div><b><ShieldCheck/>各服警告计数</b>
            <p v-for="s in result.local" :key="s.id">{{s.name}} · {{s.warnings}} 条</p>
            <p v-if="!result.local.length">暂无有效警告</p>
            <small>同一条同步警告在上方合计中只算一次。</small>
          </div>
        </div>
      </template>
      <div class="alert success" role="status" v-if="message">{{message}}<button @click="message=''">关闭</button></div>
      <Archive v-if="!records" :key="tab+revision+'-'+modified" :server="server" :uid="uid"
        :kind="tab==='summary'?'':tab" :data="data" :nickname="nickname" @changed="changed"/>
      <template v-else>
        <div class="history-filters">
          <label>逻辑服<select v-model="selected" @change="history()"><option value="">全部授权服</option>
            <option v-for="s in data.servers" :key="s.id" :value="s.id">{{s.name}}</option></select></label>
          <div v-if="tab==='events'" class="log-toggle" role="group" aria-label="游戏动态筛选">
            <button v-for="mode in ['important','all']" :key="mode" type="button" :aria-pressed="logView===mode" @click="logView=mode;history()">{{mode==='important'?'重要日志':'全部日志'}}</button>
          </div>
          <template v-if="tab==='sessions'">
            <label>开始时间<input type="datetime-local" v-model="from" @change="history()"></label>
            <label>结束时间<input type="datetime-local" v-model="until" @change="history()"></label>
          </template>
        </div>
        <small v-if="tab==='titles'">显示中心配置和最近一次策略回报。实际游戏内显示以插件为准。</small>
        <small v-if="tab==='sessions'">按事件配对。节点为当前归属，退服原因未上报。</small>
        <small v-if="tab==='events'">昵称按该服最近记录展示，双方以 UID 区分。</small>
        <p v-if="error" class="alert">{{error}}<button @click="history()">重试</button></p>
        <article v-for="(r,i) in rows" :key="i">
          <b>{{r.server}}</b>
          <template v-if="tab==='sessions'">
            <small>{{r.node||'未分配主机'}} · 入服阵营 {{r.team||'未上报'}}</small>
            <p>进入 {{fmt(r.entered)}}　→　{{r.current?'在线中':'离开 '+fmt(r.exited)}}</p>
            <small>{{lengthOf(r)}}</small>
          </template>
          <template v-else-if="tab==='events'">
            <p>{{r.nickname||'昵称未记录'}}（UID {{r.uid}}） {{words[r.kind]||r.kind}}
              <span v-if="r.other">{{r.other_name||'昵称未记录'}}（UID {{r.other}}）</span>
              <span v-if="r.state"> · {{words[r.state]||r.state}}</span></p>
            <small>{{time(r.at)}}</small>
          </template>
          <template v-else-if="tab==='actions'">
            <p>{{words[r.operation]||r.operation}} · {{r.actor||(r.role==='node'?'游戏插件':r.role==='system'?'自动处置':r.role)}}</p>
            <b v-if="r.outcome">{{outcomes[r.outcome]||r.outcome}}</b>
            <small>{{time(r.at)}} · <a :href="'/v2/audit.html?seq='+r.id+'&server='+r.server_id">查看审计 #{{r.id}}</a></small>
          </template>
          <template v-else-if="tab==='effects'">
            <p>第 {{r.count_at_trigger}} 条有效警告触发{{words[r.action]||r.action}}{{r.seconds>0?' · '+r.seconds+' 秒':''}}</p>
            <b>{{outcomes[r.outcome||'']||r.outcome}}</b>
            <p>关联警告 · {{r.original}}</p>
            <small>{{time(r.at)}} · 规则版本 {{r.rule_version}}</small>
          </template>
          <template v-else>
            <p>{{r.group_name?r.group_name+' #'+r.group_number:'无身份组'}} · {{r.custom?'个人专属 #'+r.title_number:'沿用身份组'}}</p>
            <div v-if="segments(r).length" class="title-preview"><span v-for="(part,k) in segments(r)" :key="k" :style="{color:part.color||'white'}">{{part.text}}</span></div>
            <p v-else>暂无头衔</p>
            <p>面板{{r.panel?'开放':'关闭'}} · {{r.reserved?'保留席位':'无保留席位'}} · 权限 {{r.rights.join('、')||'无'}}</p>
            <small>策略回报 {{fmt(r.acknowledged_at)}}</small>
          </template>
        </article>
        <p v-if="busy">正在读取…</p>
        <p v-else-if="!rows.length&&!error">当前范围没有符合条件的记录。</p>
        <button v-if="more&&!error" :disabled="busy" @click="history(true)">加载更多</button>
      </template>
    </template>
  </div>
</template>
