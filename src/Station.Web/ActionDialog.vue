<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: FSL-1.1-MIT -->
<script setup lang="ts">
import { onMounted, ref,watch } from 'vue'
import { api, label, type Action, type Row, type BanScope, ApiError } from './api'
interface Preset {id:string;body:string;tag:string;kind:string;version:number}
const props=defineProps<{row:Row,action:Action,unavailable:string,actor:string,canSync?:boolean}>()
const branches=ref<string[]>([]),branchStamp=ref('')
const linked=ref(false), scope=ref<BanScope>(),scopeFailed=ref(false)
const emit=defineEmits<{close:[],done:[message:string]}>()
const dialog=ref<HTMLDialogElement>()
const templates=ref<Preset[]>([]), template=ref<Preset>()
const reason=ref(''), timeHost=ref<HTMLElement>()
declare const StationDuration:{mount:(host:HTMLElement)=>{read:()=>string;shortcuts:(p:string[])=>void;preset:(t?:Preset)=>void}}
let duration:ReturnType<typeof StationDuration.mount>
watch(template,t=>{if(t)reason.value=t.body;duration.preset(t)})
const saving=ref(false), error=ref(''), failedTemplates=ref(false)
const pending=ref<Record<string,unknown>>()
const base='/api/servers/'+props.row.server.id
onMounted(async()=>{
  dialog.value?.showModal()
  if(props.action==='kick') return
  if(props.action==='ban')
    api<{scope:BanScope|null,branches?:string[],branchStamp?:string}>(base+'/ban-scope').then(r=>{branches.value=r.branches||[];branchStamp.value=r.branchStamp||'';if(props.canSync&&r.scope?.issue)scope.value=r.scope}).catch(()=>scopeFailed.value=true)
  duration=StationDuration.mount(timeHost.value!)
  api<{duration_presets:string[]}[]>(base+'/durations').then(data=>duration.shortcuts(data[0]?.duration_presets)).catch(()=>{})
  try{
    templates.value=(await api<Preset[]>(base+'/templates')).filter(t=>['both',props.action].includes(t.kind))
  }catch{failedTemplates.value=true}
})
async function cancel(){
  if(saving.value||StationFeedback.pending)return
  if(!reason.value.trim()||await StationFeedback.decide('放弃草稿','关闭后将清除本次填写的处罚内容。','discard'))emit('close')
}
async function send(){
  if(saving.value||props.unavailable||!reason.value.trim())return
  const {row,action}=props
  const kick=action==='kick'
  saving.value=true;error.value=''
  try {
    pending.value??={
      requestId:crypto.randomUUID(),expectedActor:props.actor,player:row.uid,boot:row.server.boot,session:row.session,kind:action,
      ...(kick?{message:reason.value.trim()}:{
        original:reason.value.trim(),templateId:template.value?.id,templateVersion:template.value?.version,
        duration:duration.read(),branchStamp:branchStamp.value,...(linked.value&&scope.value?{cooperation:scope.value}:{})
      })
    }
    await api(base+(kick?'/live':'/penalties'),pending.value)
    emit('done',row.nickname+'（UID '+row.uid+'） · '+(kick?'踢出指令已登记，请在指令回执中查看执行结果。':
      (linked.value?'合作组封禁':label[action])+'已登记，游戏内效果待节点确认。'))
  } catch(e) {
    const problem=e as ApiError
    if(problem.status>=400&&problem.status<500)pending.value=undefined
    error.value=problem.message
  } finally{saving.value=false}
}
</script>
<template>
  <dialog ref="dialog" aria-labelledby="action-title" @cancel.prevent="cancel">
    <form @submit.prevent="send">
      <h2 id="action-title">{{label[action]}}玩家</h2>
      <div class="subject"><b>{{row.nickname}}（UID {{row.uid}}）</b><small>{{row.server.name}} · {{action==='kick'?'仅本次连接':action==='warning'?'按本服警告规则处理':linked?'合作组封禁':branches.length?'分服组同步':'仅此逻辑服'}}</small></div>
      <fieldset :disabled="!!pending||saving">
        <small v-if="branches.length">将自动同步封禁至 {{branches.join('、')}}</small>
        <label v-if="scope" class="coop-choice"><input type="checkbox" v-model="linked">合作组封禁 · {{scope.names.join('、')}}</label>
        <small v-if="scopeFailed">未能读取封禁范围，请刷新核对分服设置。</small>
        <label v-if="templates.length">本服理由模板
          <select v-model="template">
            <option :value="undefined">手动输入</option>
            <option v-for="t in templates" :value="t" :key="t.id">{{t.tag}} · {{t.body}}</option>
          </select>
        </label>
        <small v-if="failedTemplates">模板暂不可用，可手动填写。</small>
        <div v-if="action!=='kick'" id="actionDuration" ref="timeHost"></div>
        <label>{{action==='kick'?'踢出提示':label[action]+'理由'}}
          <input v-model="reason" required maxlength="180" placeholder="输入玩家可见的提示">
        </label>
      </fieldset>
      <div class="alert" role="alert" v-if="unavailable||error">{{unavailable||error}}</div>
      <div class="row end">
        <button type="button" autofocus :disabled="saving" @click="cancel">取消</button>
        <button type="submit" :class="action==='warning'?'primary':'red'" :disabled="saving||!!unavailable||!reason.trim()">
          {{saving?'提交中…':pending?'重试原请求':linked?'确认封禁 '+scope?.servers.length+' 个服':'确认'+label[action]}}
        </button>
      </div>
    </form>
  </dialog>
</template>
<style scoped>
.coop-choice {display:flex;align-items:center;gap:8px;overflow-wrap:anywhere}
.coop-choice input {width:18px;height:18px;min-height:18px;flex:none;margin:0}
</style>
