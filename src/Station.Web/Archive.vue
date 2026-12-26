<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: FSL-1.1-MIT -->
<script setup lang="ts">
import { ref, onMounted, nextTick } from 'vue'
import { api, time, type Snapshot, type BanScope } from './api'
interface Entry {
  local_server?:string; translation_status:string; branch_batch?:string; coop_batch?:string; coop_group?:string
  id:string; kind:string; server_name:string; original:string; english?:string
  at:string; expires?:string; revoked?:string; global:boolean; ban_group?:string
  counted?:boolean; actor_name?:string; revoker_name?:string; imported:boolean
}
interface Cursor { at:string;id:string }
const props=defineProps<{server:string,uid:string,kind:string,data:Snapshot,nickname:string}>()
const emit=defineEmits<{changed:[kind:string]}>()
const picked=ref<Entry>(),confirm=ref<HTMLDialogElement>(),sending=ref(false),failure=ref('')
const linked=ref(false), releaseScope=ref<BanScope>()
async function choose(r:Entry){
  linked.value=false;releaseScope.value=undefined
  picked.value=r;failure.value=''
  await nextTick()
  confirm.value?.showModal()
  if(r.coop_batch&&props.data.permissions.includes('ban.sync')){
    try{
      const {scope}=await api<{scope:BanScope|null}>('/api/servers/'+r.local_server+'/ban-scope')
      if(picked.value?.id===r.id&&scope?.revoke&&scope.group===r.coop_group)releaseScope.value=scope
    }catch{if(picked.value?.id===r.id)failure.value='合作范围暂不可用，可单独解封。'}
  }
}
async function revoke(){
  const r=picked.value
  if(!r?.local_server||sending.value)return
  sending.value=true;failure.value=''
  try{
    await api('/api/servers/'+r.local_server+'/revoke',{
      penaltyId:r.id,expectedActor:props.data.actor,player:props.uid,
      ...(linked.value&&releaseScope.value?{cooperation:releaseScope.value}:{})
    })
    confirm.value?.close()
    emit('changed',linked.value?'cooperation':r.kind)
  }catch(e){failure.value=(e as Error).message}
  finally{sending.value=false}
}
const rows=ref<Entry[]>([]),next=ref<Cursor>(),scope=ref('')
const error=ref(''),busy=ref(false)
function state(r:Entry){
  if(r.revoked)return r.kind==='ban'?'已解封':'已撤销'
  if(r.expires&&Date.parse(r.expires)<=Date.now())return '已到期'
  return r.counted===false?'未计数':'生效中'
}
async function load(more=false){
  if(busy.value)return
  busy.value=true;error.value=''
  if(!more){rows.value=[];next.value=undefined}
  const q=new URLSearchParams({server:props.server,player:props.uid,kind:props.kind})
  if(next.value){q.set('beforeAt',next.value.at);q.set('beforeId',next.value.id)}
  try{
    const res=await api<{scope:string;rows:Entry[];next?:Cursor}>('/workspace/admin/player-archive?'+q)
    rows.value.push(...res.rows);scope.value=res.scope;next.value=res.next
  }catch(e){error.value=(e as Error).message}
  finally{busy.value=false}
}
onMounted(()=>load())
</script>
<template>
  <section>
    <h2>{{kind==='warning'?'警告记录':kind==='ban'?'封禁记录':'警告与封禁'}}</h2>
    <p v-if="scope" class="dim">{{scope==='site'?'全站档案':'授权范围内的跨服记录'}}</p>
    <article v-for="r in rows" :key="r.id">
      <b>{{r.kind==='warning'?'警告':r.global?'全局封禁':r.branch_batch?'分服组封禁':r.coop_batch?'合作组封禁':r.ban_group?'服务器组封禁':'本服封禁'}} · {{state(r)}}</b>
      <p>{{r.original}}</p><p v-if="r.english">【机器自动翻译，仅供参考】{{r.english}}</p>
      <small v-else-if="r.translation_status==='failed'">自动翻译失败，保留原文</small>
      <small v-if="r.kind==='warning'&&!r.local_server">合作组同步 · 仅来源服可撤销</small>
      <small v-if="r.ban_group">{{r.ban_group}}</small>
      <small>{{r.server_name}} · {{r.imported?'导入人':'操作人'}} {{r.actor_name||'未公开'}}</small>
      <small>{{r.imported?'导入':'处罚'}}时间　{{time(r.at)}}</small>
      <small>{{r.revoked?'原定到期':'到期时间'}}　{{r.expires?time(r.expires):'永久'}}</small>
      <small v-if="r.revoked">{{r.kind==='ban'?'解封':'撤销'}}时间　{{time(r.revoked)}}<template v-if="r.revoker_name"> · {{r.revoker_name}}</template></small>
      <button v-if="r.local_server&&data.servers.some(s=>s.id===r.local_server)&&data.permissions.includes(r.kind+'.revoke')&&!r.revoked&&(!r.expires||Date.parse(r.expires)>Date.now())"
        class="plain danger revoke" @click="choose(r)">{{r.kind==='warning'?'撤销警告':r.branch_batch?'同批解封':r.coop_batch?'解封':'解除本服封禁'}}</button>
    </article>
    <p v-if="error" role="alert">{{error}}</p><p v-else-if="busy">正在查询…</p>
    <p v-else-if="!rows.length">当前范围没有符合条件的记录。</p>
    <button v-if="next||error" :disabled="busy" @click="load(!!next)">{{error?'重新查询':'加载更多'}}</button>
    <dialog ref="confirm" aria-labelledby="revoke-title" @cancel.prevent="!sending&&confirm?.close()">
      <template v-if="picked">
        <h2 id="revoke-title">{{picked.kind==='warning'?'撤销这条警告？':picked.branch_batch?'解除当前分服组同批封禁？':linked?'解除同一批合作组封禁？':'解除这条本服封禁？'}}</h2>
        <p>{{nickname}}（UID {{uid}}） · {{picked.server_name}}</p>
        <div class="subject">{{picked.original}}<small>{{time(picked.at)}}</small></div>
        <label v-if="releaseScope" class="coop-choice"><input type="checkbox" v-model="linked" :disabled="sending">合作组解封 · {{releaseScope.names.join('、')}}</label>
        <p>{{picked.kind==='warning'?'将重新计算警告次数，已执行的处罚仍然保留。':linked||picked.branch_batch?'仅解除同一批封禁，其他封禁仍然有效。':'只解除所选记录，其他封禁仍然有效。'}}</p>
        <p v-if="failure" role="alert">{{failure}}</p>
        <div class="row end"><button autofocus :disabled="sending" @click="confirm?.close()">取消</button>
          <button class="red" :disabled="sending" @click="revoke">{{sending?'提交中…':'确认操作'}}</button>
        </div>
      </template>
    </dialog>
  </section>
</template>
<style scoped>
.coop-choice {display:flex;align-items:center;gap:8px;overflow-wrap:anywhere}
.coop-choice input {width:18px;height:18px;min-height:18px;flex:none;margin:0}
</style>
