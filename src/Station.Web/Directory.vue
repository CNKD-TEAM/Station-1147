<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: FSL-1.1-MIT -->
<script setup lang="ts">
import { onMounted, ref, watch, onUnmounted } from 'vue'
import { ChevronLeft, ChevronRight, Search, BookOpen } from 'lucide-vue-next'
import { api, time, type Server } from './api'
import PlayerIdentity from './PlayerIdentity.vue'

type Person = {
  uid:string; nickname:string|null; server_id:string; server_name:string
  last_seen:string|null; warnings:number; bans:number; status:'online'|'offline'|'unknown'
}
const props=defineProps<{servers:Server[],active:boolean,revision:number,roster:string}>()
const emit=defineEmits<{remember:[]}>()
const q=ref(''), server=ref(''), penalty=ref(''), status=ref('')
const offset=ref(0),more=ref(false),busy=ref(false),error=ref('')
const rows=ref<Person[]>([])
const labels={online:'在线',offline:'离线',unknown:'状态未知'}
let generation=0, timer:number
async function load():Promise<void>{
  clearTimeout(timer)
  const id=++generation
  busy.value=true;error.value=''
  try {
    const term=q.value.trim().replace(/^uid\s*[:：#]?\s*(\d+)$/i,'$1')
    const params=new URLSearchParams({q:term,server:server.value,status:status.value,
      penalty:penalty.value,offset:String(offset.value)})
    const result=await api<{rows:Person[],more:boolean}>('/workspace/admin/v2/players?'+params)
    if(id!==generation)return
    if(!result.rows.length&&offset.value>0){offset.value=0;return load()}
    rows.value=result.rows;more.value=result.more
  } catch(e){
    if(id===generation){error.value=(e as Error).message;rows.value=[];more.value=false}
  } finally{if(id===generation)busy.value=false}
}
function reset(){q.value='';server.value='';status.value='';penalty.value='';filter()}
function filter(delay=0){
  ++generation;busy.value=true;clearTimeout(timer);offset.value=0;rows.value=[]
  timer=window.setTimeout(load,delay)
}
function step(n:number){if(busy.value)return;offset.value+=n*25;rows.value=[];load()}
watch(()=>[props.revision,props.roster],([rev,list],[prev,old])=>{
  if(props.active && (rev!==prev||list!==old))load()
})
watch(()=>props.active,active=>{
  if(active)load()
  else{generation++;clearTimeout(timer);busy.value=false}
})
onMounted(()=>{if(props.active)load()})
onUnmounted(()=>{generation++;clearTimeout(timer)})
</script>

<template>
  <section class="card directory">
    <div class="filters">
      <label class="find"><Search/><input id="directory-search" type="search" v-model="q" maxlength="80"
        @input="filter(280)" @keydown.enter="load" aria-label="搜索玩家目录" placeholder="昵称、曾用名或 UID"></label>
      <select aria-label="玩家所在服" v-model="server" @change="filter()">
        <option value="">全部授权服</option>
        <option v-for="s in servers" :key="s.id" :value="s.id">{{s.name}}</option>
      </select>
      <select aria-label="在线状态" v-model="status" @change="filter()">
        <option value="">在线状态</option>
        <option v-for="(name,key) in labels" :key="key" :value="key">{{name}}</option>
      </select>
      <select aria-label="有效处罚" v-model="penalty" @change="filter()">
        <option value="">全部记录</option><option value="clean">无有效处罚</option>
        <option value="warning">有有效警告</option><option value="ban">封禁中</option>
      </select>
      <button class="plain" @click="reset">重置</button>
    </div>
    <p v-if="error" class="alert" role="alert">{{error}}<button @click="load">重试</button></p>
    <table v-else-if="rows.length" aria-label="玩家目录">
      <thead><tr><th>玩家 / UID</th><th>最近所在服</th><th>有效警告</th><th>状态</th><th>生效封禁</th><th>档案</th></tr></thead>
      <tbody>
        <tr v-for="p in rows" :key="p.uid" :data-player="p.uid">
          <td><PlayerIdentity :nickname="p.nickname" :uid="p.uid" @remember="emit('remember')"
            :href="'#/player/'+p.server_id+'/'+p.uid+'?from=directory'"/></td>
          <td data-label="最近所在服">{{p.last_seen?p.server_name:'未知'}}<small>{{p.last_seen?time(p.last_seen):'仅有管理记录'}}</small></td>
          <td data-label="有效警告">{{p.warnings?p.warnings+' 条':'无'}}</td>
          <td><span :class="['badge',{quiet:p.status!=='online'}]">{{labels[p.status]}}</span></td>
          <td data-label="生效封禁" :class="{danger:p.bans}">{{p.bans?p.bans+' 条':'无'}}</td>
          <td><a :href="'#/player/'+p.server_id+'/'+p.uid+'?from=directory'" @click="emit('remember')">查看档案</a></td>
        </tr>
      </tbody>
    </table>
    <div v-else class="empty"><BookOpen/><h2>{{busy?'正在查询…':'未找到可见记录'}}</h2>
      <button v-if="!busy" @click="reset">清除筛选</button></div>
    <div class="pager"><span>本页 {{rows.length}} 人</span>
      <button aria-label="上一页" :disabled="busy||!offset" @click="step(-1)"><ChevronLeft/></button>
      第 {{1+offset/25}} 页
      <button aria-label="下一页" :disabled="busy||!more" @click="step(1)"><ChevronRight/></button>
    </div>
  </section>
  <small class="tip">警告按记录去重。任一所选服没有近期名单时，未出现在名单上的玩家显示为状态未知。</small>
</template>
