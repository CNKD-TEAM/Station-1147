<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: FSL-1.1-MIT -->
<script setup lang="ts">
import {ref,computed,onMounted} from 'vue'
import {Folder,FileText,ArrowLeft,RefreshCw} from 'lucide-vue-next'
import {api} from './api'
import {panelLink,panelId,panelAddressError,validPanelId} from './panelLink'
const props=defineProps<{server:string;actor:string;panel:boolean;saved:boolean;direct:boolean;view:string;system:boolean;locked:boolean}>()
const emit=defineEmits<{updated:[]}>()
const address=ref(''),daemon=ref(''),instance=ref(''),secret=ref('')
const httpConfirmed=ref(false)
const isHttp=computed(()=>panelLink(address.value)?.address.startsWith('http:')===true)
const needsAck=computed(()=>isHttp.value&&!httpConfirmed.value)
interface Choice{daemon:string;instance:string;name:string;host:string;remark:string;status:number|null}
interface NodeChoice{daemon:string;host:string;remark:string;available:boolean}
interface Discovery{items:Choice[];nodes?:NodeChoice[];more?:boolean;warning?:string}
const submitted=ref(false),importNote=ref(''),manual=ref(false),queried=ref(false)
const nodes=ref<NodeChoice[]>([]),assigned=ref<Choice[]>([]),choices=ref<Choice[]>([])
const node=ref(''),filter=ref(''),offset=ref(0),more=ref(false)
const currentNode=computed(()=>nodes.value.find(n=>n.daemon===node.value))
const matches=computed(()=>choices.value.filter(item=>[item.name,item.host,item.remark,item.daemon,item.instance].join(' ').toLowerCase().includes(filter.value.trim().toLowerCase())))
const selected=computed(()=>choices.value.find(x=>x.daemon===daemon.value&&x.instance===instance.value))
function resetChoices(){
  daemon.value=instance.value=filter.value=''
  choices.value=[];more.value=false;offset.value=0;fail.value=notice.value=''
}
function invalidate(changedAddress=false){
  if(changedAddress){secret.value='';httpConfirmed.value=false}
  if(!manual.value||changedAddress)resetChoices()
  nodes.value=[];node.value='';assigned.value=[];queried.value=submitted.value=false
  importNote.value=fail.value=notice.value=''
}
async function discover(kind:'discover'|'nodeInstances'='discover',next=0){
  if(busy.value)return
  submitted.value=true
  if(needsAck.value||addressError.value||secret.value.length<8||/\s/.test(secret.value))return
  resetChoices()
  if(kind==='discover'){nodes.value=[];assigned.value=[];node.value='';queried.value=false}
  if(kind==='nodeInstances'&&!node.value){choices.value=assigned.value;return}
  busy.value=true
  try{
    const answer=await api<Discovery>('/workspace/admin/v2/fleet/'+props.server+'/desk',
      {actor:props.actor,action:kind,address:address.value,allowHttp:isHttp.value&&httpConfirmed.value,key:secret.value,daemon:node.value,page:next})
    if(kind==='discover'){
      nodes.value=answer.nodes||[];assigned.value=answer.items;queried.value=true
    }
    choices.value=answer.items;offset.value=next;more.value=!!answer.more
    notice.value=answer.warning||''
  }catch(e){fail.value=(e as Error).message}finally{busy.value=false}
}
const addressError=computed(()=>panelAddressError(address.value))
function parseAddress(){
  const link=panelLink(address.value)
  importNote.value=''
  if(!link)return
  address.value=link.address
  if(link.daemon===undefined&&link.instance===undefined)return
  manual.value=true
  daemon.value=validPanelId(link.daemon??'')?link.daemon!:''
  instance.value=validPanelId(link.instance??'')?link.instance!:''
  importNote.value=daemon.value&&instance.value?'已提取两个 ID，请核对后绑定。':'链接中的 ID 不完整或有冲突，请核对后补填。'
}
function cleanId(field:'daemon'|'instance'){
  const item=field==='daemon'?daemon:instance
  const cleaned=panelId(item.value,field)
  if(cleaned!==item.value&&validPanelId(cleaned))importNote.value='已提取 32 位 ID，请核对。'
  item.value=cleaned
}
async function bind(remove=false){
  if(!remove){
    submitted.value=true
    if(!manual.value&&!selected.value)return
    parseAddress()
    cleanId('daemon');cleanId('instance')
    if(needsAck.value||addressError.value||!validPanelId(daemon.value)||!validPanelId(instance.value)||secret.value.length<8||/\s/.test(secret.value))return
  }
  if(busy.value||!await StationFeedback.decide(remove?'解除绑定':'验证并绑定',remove?'解除当前逻辑服的 MCSManager 绑定？游戏进程会保持原样。':'确认将密钥发送至 '+address.value+' 核验实例 '+instance.value+'？绑定不会启停游戏。',remove||isHttp.value?'danger':'normal'))return
  busy.value=true;fail.value=''
  try{
    await api('/workspace/admin/v2/fleet/'+props.server+'/desk',{actor:props.actor,action:remove?'unbind':'bind',
      ...remove?{}:{address:address.value,daemon:daemon.value,instance:instance.value,allowHttp:isHttp.value&&httpConfirmed.value,key:secret.value}})
    notice.value=remove?'已解除绑定':'已核对并保存实例'
    emit('updated')
  }catch(e){fail.value=(e as Error).message}finally{secret.value='';busy.value=false;queried.value=false;choices.value=[];nodes.value=[];assigned.value=[];node.value='';submitted.value=false}
}
interface Entry{name:string;folder:boolean;size:number;readable:boolean;pid?:number;memory?:number;game?:boolean}
interface Result{items?:Entry[];total?:number;hash?:string;text?:string;pid?:number;auto?:boolean;restart?:boolean;status?:number;stamp?:string}
const info=ref<Result>(),mode=ref(''),dir=ref(''),page=ref(0),rows=ref<Entry[]>([]),total=ref(0)
const busy=ref(false),notice=ref(''),fail=ref(''),file=ref(''),text=ref(''),hash=ref(''),query=ref('')
const status:Record<number,string>={[-1]:'忙碌',0:'已停止',1:'停止中',2:'启动中',3:'运行中'}
const filtered=computed(()=>rows.value.filter(x=>(x.name+' '+(x.pid||'')).toLowerCase().includes(query.value.toLowerCase())))
async function call(action:string,path='',next=0){
  if(busy.value)return
  const decisions:Record<string,[string,string,'danger'|'near']>={
    kill:['立即结束实例','所有玩家将断开，未保存的进度可能丢失。','danger'],
    stop:['停止实例','在线玩家将断开。实例会保持停止，直到再次启动。','danger'],
    restart:['重启实例','在线玩家将断开，实例停止后将重新启动。','danger'],
    open:['启动实例','将通过 MCSManager 启动当前实例。','near'],
    autoOn:['启用自动启动','面板将按启动策略拉起当前实例。','near'],
    autoOff:['关闭自动启动','当前实例将不再自动启动。','near'],
    restartOn:['启用自动重启','当前实例退出后将自动重启。','near'],
    restartOff:['关闭自动重启','当前实例退出后将保持停止。','near'],
    save:['保存文件','将覆盖 '+path+' 的当前内容。','danger']
  }
  const target=props.server,actor=props.actor
  if(decisions[action]&&!await StationFeedback.decide(...decisions[action]))return
  if(target!==props.server||actor!==props.actor||busy.value)return
  busy.value=true;fail.value='';notice.value=''
  const request=(a:string)=>api<Result>('/workspace/admin/v2/fleet/'+props.server+'/desk',{actor:props.actor,action:a,stamp:info.value?.stamp,page:next,path,...(a==='save'?{hash:hash.value,text:text.value}:{})})
  try{
    const data=await request(action)
    if(action==='info')info.value=data
    else if(action==='list'||action==='processes'){
      mode.value=action;rows.value=data.items||[];total.value=data.total||0;dir.value=path;page.value=next;query.value='';file.value=''
    }else if(action==='read'){
      file.value=path;text.value=data.text||'';hash.value=data.hash||''
    }else if(action==='save'){
      hash.value=data.hash||'';notice.value='保存成功'
    }else{
      notice.value='请求已提交，请刷新确认实际状态。';info.value=undefined;info.value=await request('info')
    }
  }catch(e){fail.value=(e as Error).message}finally{busy.value=false}
}
function child(name:string){return dir.value?dir.value+'/'+name:name}
function download(){
  const a=document.createElement('a');a.href=URL.createObjectURL(new Blob([text.value],{type:'text/plain'}));a.download=file.value.split('/').pop()||'file.txt';a.click();setTimeout(()=>URL.revokeObjectURL(a.href),2000)
}
onMounted(()=>{
  if(props.direct&&!props.panel)return
  if(props.view==='files')call('list')
  else if(props.panel)call('info')
  else if(props.system)call('processes')
})
</script>
<template>
<section class="desk">
  <template v-if="direct&&!panel">
    <h3>连接 MCSManager</h3>
    <p>查询只读取可用实例。选择并确认后才会保存绑定，不会启停游戏。</p>
    <p role="alert" v-if="fail">{{fail}}</p>
    <form class="binding-form" novalidate @submit.prevent="manual?bind():discover()">
      <label>面板地址或实例链接
        <input type="url" required v-model.trim="address" autocomplete="off" placeholder="https://panel.example.com" :disabled="busy" @input="invalidate(true)" @change="parseAddress" @paste.prevent="invalidate(true);address=$event.clipboardData?.getData('text/plain').trim()||'';parseAddress()">
        <small v-if="importNote" role="status">{{importNote}}</small>
        <small v-if="(address||submitted)&&addressError" role="alert">{{addressError}}</small>
      </label>
      <label>API 密钥<input type="password" required autocomplete="new-password" :disabled="busy||needsAck||!!addressError" v-model.trim="secret" @input="invalidate()" placeholder="使用仅授权游戏服的密钥">
        <small v-if="submitted&&!addressError&&(secret.length<8||/\s/.test(secret))" role="alert">请填写有效的 API 密钥，不能包含空格。</small>
      </label>
      <label class="http-warning" v-if="isHttp&&!addressError">
        <input type="checkbox" v-model="httpConfirmed" :disabled="busy" @change="invalidate()">
        <span>我同意使用 HTTP 连接 {{address}}。查询和绑定后的操作都会明文传输密钥和数据，可能被截取或篡改。请使用仅限目标实例的专用密钥。</span>
      </label>
      <button v-if="!manual" class="primary" :disabled="busy||needsAck">{{busy?'处理中…':queried?'重新查询':'查询实例'}}</button>
      <template v-if="manual">
      <label>节点 ID（daemonId）
        <input required v-model.trim="daemon" autocomplete="off" spellcheck="false" placeholder="32 位节点 ID" @input="importNote=''" @change="cleanId('daemon')" @paste.prevent="daemon=$event.clipboardData?.getData('text/plain')||'';cleanId('daemon')">
        <small v-if="(daemon||submitted)&&!validPanelId(daemon)" role="alert">请输入 32 位节点 ID，仅含 0–9、a–f。当前 {{daemon.length}} 位。</small>
      </label>
      <label>实例 ID（instanceId 或 uuid）
        <input required v-model.trim="instance" autocomplete="off" spellcheck="false" placeholder="32 位实例 ID" @input="importNote=''" @change="cleanId('instance')" @paste.prevent="instance=$event.clipboardData?.getData('text/plain')||'';cleanId('instance')">
        <small v-if="(instance||submitted)&&!validPanelId(instance)" role="alert">请输入 32 位实例 ID，仅含 0–9、a–f。当前 {{instance.length}} 位。</small>
      </label>
      <button class="primary" :disabled="busy||needsAck">验证并绑定</button>
      </template>
    </form>
    <template v-if="queried&&!manual">
      <div class="binding-form">
        <label v-if="nodes.length">选择节点
          <select v-model="node" :disabled="busy" @change="discover('nodeInstances')">
            <option value="">账号直接授权的实例</option>
            <option v-for="n in nodes" :key="n.daemon" :value="n.daemon" :disabled="!n.available">{{n.remark}} {{n.host||n.daemon}} {{n.available?'':' · 离线'}}</option>
          </select>
        </label>
        <label v-if="choices.length">筛选当前列表<input v-model="filter" type="search" placeholder="实例名、节点地址或 ID"></label>
      </div>
      <p v-if="!busy&&!fail&&!matches.length" role="status">{{choices.length?'没有匹配的实例':nodes.length&&!node?'请先选择节点':'未查到实例，请核对本账号的实例授权。'}}</p>
      <button v-for="x in matches" type="button" class="choice" :disabled="busy" :aria-pressed="daemon===x.daemon&&instance===x.instance" :key="x.daemon+x.instance" @click="daemon=x.daemon;instance=x.instance">
        <strong>{{x.name||'未命名实例'}}</strong> · {{x.status===null?'状态未知':status[x.status]}}
        <small>节点　{{x.remark||currentNode?.remark}} {{x.host||currentNode?.host||x.daemon}}</small>
        <small>实例　{{x.instance}}</small>
      </button>
      <div v-if="more||offset" class="fline"><button :disabled="busy||!offset" @click="discover('nodeInstances',offset-1)">上一页</button>第 {{offset+1}} 页<button :disabled="busy||!more" @click="discover('nodeInstances',offset+1)">下一页</button></div>
      <div v-if="selected" class="fline">
        <strong>已选 {{selected.name||selected.instance}}</strong>
        <button class="primary" :disabled="busy" @click="bind()">验证并绑定</button>
      </div>
    </template>
    <button type="button" :disabled="busy" @click="manual=!manual;invalidate();resetChoices()">{{manual?'返回自动查询':'手动填写节点和实例 ID'}}</button>
  </template>
  <template v-if="panel&&view==='process'">
    <div class="fline"><strong>MCSM 实例</strong><button @click="call('info')" :disabled="busy"><RefreshCw :size="14"/> 刷新</button></div>
    <button v-if="saved" :disabled="busy" @click="bind(true)">解除绑定</button>
    <template v-if="info">
      <p>{{status[info.status??-1]}} · PID {{info.pid||'—'}} · 开机启动{{info.auto?'已开':'已关'}} · 退出后重启{{info.restart?'已开':'已关'}}</p>
      <div class="fline">
        <button v-if="info.status===0" class="primary" :disabled="busy||locked" @click="call('open')">启动游戏</button>
        <button v-if="info.status===3" :disabled="busy||locked" @click="call('restart')">重启实例</button>
        <button :disabled="busy||locked" @click="call(info.restart?'restartOff':'restartOn')">{{info.restart?'关闭':'开启'}}退出后重启</button>
        <button v-if="info.status===3" :disabled="busy" @click="call('stop')">停止游戏</button>
        <button v-if="info.status===3||info.status===1" class="danger" :disabled="busy" @click="call('kill')">结束实例进程</button>
        <button :disabled="busy||locked" @click="call(info.auto?'autoOff':'autoOn')">{{info.auto?'关闭':'开启'}}开机启动</button>
      </div>
    </template>
  </template>
  <div class="fline">
    <button v-if="view==='files'&&(!direct||panel)" :disabled="busy" @click="call('list')"><Folder :size="15"/> 打开根目录</button>
    <button v-if="system&&view==='process'" :disabled="busy" @click="call('processes')">主机进程</button>
    <button v-if="mode==='list'&&!file" :disabled="busy" @click="call('list',dir,page)">刷新目录</button>
  </div>
  <small v-if="busy">正在等待实例回报…</small><p role="alert" v-if="fail&&(!direct||panel)">{{fail}}</p><p v-if="notice">{{notice}}</p>
  <template v-if="file&&mode">
    <div class="fline"><button :disabled="busy" @click="file=''"><ArrowLeft :size="15"/> 返回</button><b>{{file}}</b></div>
    <textarea v-model="text" aria-label="文件内容" :readonly="busy||file.toLowerCase().endsWith('.log')" spellcheck="false"></textarea>
    <div class="fline"><button @click="download">下载文本</button><button v-if="!file.toLowerCase().endsWith('.log')" class="primary" :disabled="busy" @click="call('save',file)">保存文件</button></div>
  </template>
  <template v-else-if="mode">
    <div class="fline"><button v-if="dir" :disabled="busy" @click="call('list',dir.split('/').slice(0,-1).join('/'))">上一级</button>
      <strong>{{mode==='list'?'游戏根目录 / '+dir:'系统进程 · 只读'}}</strong></div>
    <small>{{mode==='list'?'可查看和编辑 64 KB 内的普通文本。日志只读，程序、凭据和受保护的配置不可编辑。':'仅支持结束本服接管的游戏进程。'}}</small>
    <input v-model.trim="query" placeholder="筛选当前页" aria-label="筛选当前页">
    <button v-for="x in filtered" :key="x.name+String(x.pid)" class="entry" :disabled="busy||mode==='processes'||(!x.folder&&!x.readable)" @click="call(x.folder?'list':'read',child(x.name))">
      <component :is="x.folder?Folder:FileText" :size="16"/><span>{{x.name}} {{x.game?' · 本服':''}}</span>
      <small>{{mode==='processes'?'PID '+x.pid+' · '+Math.round((x.memory||0)/1048576)+' MB':x.folder?'目录':x.size+' B'}}</small>
    </button>
    <p v-if="!filtered.length">当前页没有可显示的项目</p>
    <div class="fline" v-if="mode==='list'&&total>50"><button :disabled="!page||busy" @click="call('list',dir,page-1)">上一页</button>第 {{page+1}} 页<button :disabled="busy||(page+1)*50>=total" @click="call('list',dir,page+1)">下一页</button></div>
  </template>
</section>
</template>
<style scoped>
.desk{border-top:1px solid var(--line);margin-top:18px;padding-top:6px;overflow-wrap:anywhere}.desk .fline,.desk input{margin:12px 0}.desk .entry{display:flex;gap:8px;border:0;border-bottom:1px solid var(--line);width:100%;padding:12px 4px;text-align:left;align-items:center;border-radius:0}.entry span{flex:1;min-width:0}.entry:disabled{opacity:.8}.desk textarea{width:100%;min-height:230px;font:14px/1.65 Consolas,monospace}.desk [role=alert]{color:var(--ink);border-inline-start:3px solid #e77552;padding-inline-start:10px}.binding-form{display:grid;gap:12px;grid-template-columns:repeat(auto-fit,minmax(min(100%,245px),1fr));align-items:end}.binding-form select{width:100%;min-width:0;margin:12px 0}.desk .choice{display:block;margin-bottom:8px;width:100%;padding:12px;white-space:normal;overflow-wrap:anywhere;text-align:left;line-height:1.55}.choice small{display:block}.desk .choice[aria-pressed=true]{outline:2px solid var(--brand,#2679df);outline-offset:-2px}.binding-form label{align-self:start;min-width:0}.binding-form small{display:block;padding-block:4px;line-height:1.55}.binding-form button{margin-bottom:12px;min-height:44px}.binding-form input{display:block;min-width:0;width:100%}.binding-form .http-warning{display:flex;gap:10px;grid-column:1/-1;padding:12px 14px;line-height:1.6;border-inline-start:3px solid #d97706;background:rgba(217,119,6,.10);cursor:pointer}.binding-form .http-warning input{flex:none;width:18px;height:18px;margin:3px 0;min-height:0;padding:0}.desk .entry small{white-space:nowrap}
</style>
