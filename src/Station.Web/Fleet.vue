<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: FSL-1.1-MIT -->
<script setup lang="ts">
import {ref,computed,onMounted,onUnmounted,watch,nextTick} from 'vue'
import {Server,RefreshCw,Trash2,Plus,Search,ArrowLeft} from 'lucide-vue-next'
import InstanceDesk from './InstanceDesk.vue'
import {updatePlan} from './updatePlan'
import {api,ApiError,time} from './api'

interface PluginPolicy {latest:string|null;digest:string|null;revision:number;minimum:string|null}
interface Item {
  node_version?:string|null
  node_updater?:boolean;node_job?:string|null;node_target?:string|null;rollout?:string|null
  startup_hint?:string|null;round_state?:string|null
  process_ack_revision:number|null
  deploy_mode:string|null; deploy_port:number|null; deploy_revision:number
  panel_stamp?:string;panel_http?:boolean;panel_busy?:boolean;panel_phase?:string;panel_detail?:string;plugin_boot?:string
  offer?:{ready:boolean;hint:string}|null; plugin_source:string|null
  update_only?:boolean;plugin_release?:string|null;plugin_stop_pinned?:boolean;updater_online?:boolean
  plugin_job:string|null;plugin_verified:string|null;plugin_target:string|null;updater_seen:string|null
  id:string; name:string; workspace:string; host:string; game_kind:string; duty:string
  node_resume:boolean;panel_saved:boolean;mcsm:boolean;boot_resume:boolean;host_boot:number|null;game_session:string|null;game_pid:number|null;node_elevated:boolean|null;node_service:boolean|null
  revision:number; credential_revision:number; issued:boolean; process_status:string; process_owner:string
  plugin_seen:string; plugin_version:string; plugin_online:boolean; desired_process:string; process_control_v2:boolean; last_poll:string; process_reported_at:string
  recent:boolean; connected:boolean; players:number|null; maintenance:boolean; center_locked:boolean
  restart_paused:boolean; restart_pending:boolean; ever_connected:boolean; retired_at:string
  removed_by_center:boolean; retired_by:string; refresh_requested:string; refresh_confirmed:string; refresh_attempts:number; successor_id:string; package_port:number; space:string; histories:number; penalties:number; tasks:number; cases:number
  appeal:string; description:string; applicant:string; decision:string; comment:string
}
interface Team {id:string;version:number;name:string;duty:string;servers:string[];members:string[];names:string[]}
interface Grant {server_id:string;account_id:string;name:string;duty:string}
interface Account {id:string;name:string;email:string}
interface Inventory {pilot?:{node:string|null;plugin:string|null}|null;nodeLatest?:string|null;nodeDigest?:string|null;plugin:PluginPolicy;role:string; actor:string; platform:boolean; name:string; rows:Item[];grants:Grant[];teams:Team[];spaces:{id:string;name:string;owner:string}[]}
const titles:Record<string,string>={bootOn:'开启开机恢复',bootOff:'关闭开机恢复',terminate:'立即结束游戏进程',sync:'重新同步策略',team:'中心运维组',transfer:'移交空间',rename:'修改服名',create:'创建逻辑服',remove:'移入回收站',detach:'仅移除接入',restore:'恢复逻辑服',start:'启动游戏',stop:'停止游戏',pause:'暂停自动重启',resume:'恢复自动重启',restart:'安全重启',reset:'解除故障并启动',maintain:'停服维护',end:'结束维护',lock:'中心锁定',unlock:'解除锁定',appeal:'申请复核',review:'处理复核',grant:'分配运维权限',files:'下载更新包',install:'下载插件和守护程序'}
const duties:Record<string,string>={owner:'服主',platform:'中心管理员',observer:'观察员',operator:'运维员',supervisor:'运维主管',remove:'收回权限'}
const labels:Record<string,string>={running:'运行中',stopped:'已停止',starting:'启动中',stopping:'停止中',restart_limit:'频繁崩溃，已挂起',cooldown:'等待重启',supervisor_error:'守护故障',untracked_process:'发现未接管进程',stop_requires_operator:'需本机停服',external:'外部托管'}
const path='/workspace/admin/v2/fleet'
const deploymentNames:Record<string,string>={managed:'独立服务器守护',platform:'云面板与独立节点',mcsm:'仅插件直连'}
titles.deploy='更改部署方式'
titles.handover='原游戏退出后由守护启动'
titles.setup='下载一键安装器'
titles.install='签发新凭据并下载完整压缩包'
const data=ref<Inventory>(),search=ref(''),bin=ref(false),selected=ref(new URLSearchParams(location.search).get('server')||''),error=ref(''),message=ref(''),refreshing=ref(false),busy=ref(false)
const dialog=ref<HTMLDialogElement>(),mode=ref(''),target=ref<Item>(),issue=ref(''),request=ref(''),entry=ref(''),decision=ref('reject'),account=ref(''),level=ref('observer')
const draft=ref<Team>(), teamQuery=ref('')
function editTeam(t?:Team){
  open('team')
  teamQuery.value=''
  draft.value=t?{...t,servers:[...t.servers],members:[...t.members],names:[...t.names]}:
    {id:crypto.randomUUID(),version:0,name:'',duty:'observer',servers:[],members:[],names:[]}
}
function addMember(a:Account){
  const t=draft.value
  if(!t||t.members.includes(a.id))return
  t.members.push(a.id);t.names.push(a.name)
}
async function saveTeam(remove=false){
  const t=draft.value
  if(!t||!data.value||busy.value)return
  if(remove&&!await StationFeedback.decide('删除运维组','删除「'+t.name+'」并撤销该组全部授权？其他授权保留。'))return
  if(!remove&&t.duty==='supervisor'&&!await StationFeedback.decide('授予主管权限','授予 '+t.members.length+' 人在 '+t.servers.length+' 台逻辑服上的锁定、复核和移除权限？'))return
  busy.value=true
  try{
    await api(path+'/teams',{...t,actor:data.value.actor,action:remove?'delete':'save'})
    dialog.value?.close();message.value=remove?'运维组已删除，其他来源的权限保留。':'运维组已保存，权限按所有来源中的最高级别生效。'
    await refresh()
  }catch(e){issue.value=(e as Error).message}finally{busy.value=false}
}
const game=ref('classified'),destination=ref('')
const accounts=ref<Account[]>([]),port=ref<number|undefined>(),hosting=ref('platform'),confirmed=ref(false),updated=ref('')
const rows=computed(()=>data.value?.rows||[])
const active=computed(()=>rows.value.filter(s=>!s.retired_at))
const stateFilter=ref('')
const fault=(s:Item)=>s.recent&&['restart_limit','supervisor_error','untracked_process','stop_requires_operator'].includes(s.process_status)
const attention=(s:Item)=>fault(s)||s.ever_connected&&(!s.connected||s.process_owner==='managed'&&!s.recent||s.process_status==='running'&&!s.plugin_online||!!readiness(s)?.warning)
const list=computed(()=>rows.value.filter(s=>{
  if(Boolean(s.retired_at)!==bin.value)return false
  const ownerName=data.value?.spaces.find(w=>w.id===s.space)?.owner
  if(![s.name,s.workspace,s.id,s.host,s.plugin_version,s.node_version,ownerName].join(' ').toLowerCase().includes(search.value.trim().toLowerCase()))return false
  switch(stateFilter.value){
    case 'available':return s.offer?.ready
    case 'updates':return needsUpdate(s)
    case 'attention':return attention(s)
    case 'locked':return s.center_locked
    case 'waiting':return !s.ever_connected
    case 'pending':return s.appeal&&!s.decision
    case 'sync':return s.refresh_requested&&!s.refresh_confirmed
    case '':return true
    default:return s.process_owner===stateFilter.value
  }
}))
const row=computed(()=>selected.value?list.value.find(s=>s.id===selected.value):list.value[0])
const preflight=computed(()=>row.value&&data.value?updatePlan(row.value,data.value.plugin.latest,data.value.nodeLatest):null)
function savePlan(){
  if(!preflight.value||!data.value||(!data.value.platform&&!owner.value))return
  const bytes=new Blob([JSON.stringify(preflight.value,null,2)],{type:'application/json'})
  const a=document.createElement('a')
  a.href=URL.createObjectURL(bytes)
  a.download='station-update-check.json'
  a.click()
  setTimeout(()=>URL.revokeObjectURL(a.href),60000)
}
const deskRoute=new URLSearchParams(location.search).get('area')
const initialDesk=deskRoute==='files'||deskRoute==='process'?deskRoute:''
const area=ref(initialDesk||'runtime')
const inDesk=computed(()=>!bin.value&&(area.value==='files'||area.value==='process'))
watch(area,tab=>{
  const url=new URL(location.href)
  if(tab==='files'||tab==='process')url.searchParams.set('area',tab)
  else url.searchParams.delete('area')
  history.replaceState(null,'',url)
  window.dispatchEvent(new Event('station-area'))
})
const fleetFilters=computed(()=>[
  {key:'',label:'在用逻辑服',value:active.value.length},
  {key:'attention',label:'需要检查',value:active.value.filter(attention).length},
  {key:'waiting',label:'待接入',value:active.value.filter(s=>!s.ever_connected).length},
  {key:'updates',label:'插件待更新',value:pending.value}
])
function showFilter(key:string){
  switchList(false)
  stateFilter.value=key
}
function chooseServer(id:string){
  selected.value=id
  message.value=''
}
watch(()=>row.value?.id,id=>{
  if(!data.value)return
  if(id&&!selected.value)selected.value=id
  const url=new URL(location.href)
  if(id&&!bin.value)url.searchParams.set('server',id)
  else url.searchParams.delete('server')
  history.replaceState(null,'',url)
  area.value=bin.value?'access':(area.value==='process'||area.value==='files')?area.value:owner.value&&!row.value?.ever_connected?'install':'runtime'
})
watch([stateFilter,search],()=>{selected.value=''}, {flush:'sync'})
const grants=computed(()=>data.value?.grants.filter(g=>g.server_id===row.value?.id)||[])
const canManage=computed(()=>['supervisor','platform'].includes(row.value?.duty||''))
const owner=computed(()=>data.value?.role==='owner')
const risky=computed(()=>['remove','detach','stop','terminate','lock','maintain','transfer'].includes(mode.value))
const managed=(s:Item)=>s.process_owner==='managed'&&s.recent
const stopping=ref('')
const canEnd=(s:Item)=>!!(owner.value||data.value?.platform)&&managed(s)&&!s.mcsm&&!s.center_locked&&
  !!s.game_session&&!!s.game_pid&&['running','stopping','stop_requires_operator'].includes(s.process_status)
async function stopGame(s:Item){
  const d=data.value
  if(!d||busy.value||sending.value||stopping.value||!canEnd(s)||row.value?.id!==s.id)return
  const session=s.game_session
  if(!await StationFeedback.decide('立即停服','将结束「'+s.name+'」的游戏进程，在线玩家会断开，未保存的进度可能丢失。'+(cycling(s)?'本次自动开服也将中断。':'守护程序将继续运行。')))return
  stopping.value=s.id
  message.value='正在停止「'+s.name+'」…'
  error.value=''
  try{
    await api(path+'/'+s.id,{action:'terminate',actor:d.actor,revision:s.revision,session,requestId:crypto.randomUUID()})
    for(let i=0;i<12;i++){
      await new Promise(resolve=>setTimeout(resolve,1800))
      if(data.value?.actor!==d.actor||row.value?.id!==s.id)return
      await refresh()
      const next=row.value
      if(!next||next.id!==s.id)return
      if(next.process_status==='stopped'&&!next.game_session&&next.process_ack_revision===next.revision){
        message.value='「'+s.name+'」已停止，守护程序保持在线。'
        return
      }
      if(next.game_session&&next.game_session!==session){
        message.value='游戏进程已变更，未对新进程补发停止指令。'
        return
      }
    }
    message.value='未收到停止回报，请查看节点状态。'
  }catch(e){
    message.value=''
    error.value=(e as Error).message
  }finally{stopping.value=''}
}
function readiness(s:Item){
  if(s.game_kind!=='classified'||s.retired_at||!s.connected)return
  if(s.process_owner==='managed'&&(!s.recent||s.process_status!=='running'))return
  if(!s.plugin_online){
    if(s.process_owner==='managed')return {label:'等待插件回报',warning:'进程已启动，尚未收到有效心跳。请检查本服 Plugins 目录和节点窗口。'}
    return
  }
  switch(s.round_state){
    case 'started':return {label:'回合进行中'}
    case 'waiting':return {label:'已就绪 · 等待开局'}
    case 'unavailable':return {label:'游戏未就绪',warning:'插件已连接，正在等待回合管理器。若持续未就绪，请检查游戏启动日志、UDP 监听和主服务器连接。'}
    default:return {label:'就绪状态未知',warning:'插件已连接，尚未收到可识别的回合状态。'}
  }
}
function status(s:Item){
  if(s.retired_at)return '已移除'
  if(!s.ever_connected)return '待接入'
  if(!s.connected)return '节点离线'
  const state=readiness(s)
  if(state)return state.label
  if(s.process_owner==='platform')return '外部托管'
  if(!s.recent)return '进程未回报'
  return labels[s.process_status]||'待确认'
}
const minimum=ref(''),editRevision=ref(-1),sending=ref(false)
const needsUpdate=(s:Item)=>!!s.plugin_target&&!s.plugin_verified
const pending=computed(()=>active.value.filter(needsUpdate).length)
const available=computed(()=>active.value.filter(s=>s.offer?.ready).length)
async function ownerUpdate(s:Item){
  const d=data.value
  if(!d||!owner.value||!s.offer?.ready||sending.value||refreshing.value)return
  const note=s.mcsm?[
    s.plugin_online?'检查空服后自动停服、备份、替换并恢复运行。若启动验证失败将尝试回滚。':'仅当面板确认已停服时更新。完成后保持停服。',
    '中心将核对 Station/direct.txt 中的直连凭据。备份存放在 Station/Backups。',
    s.panel_http?'此面板使用 HTTP，面板密钥、直连凭据和插件文件会明文传输，有泄露或被篡改的风险。确认继续？':''
  ].filter(Boolean).join('\n'):s.process_status==='running'?'更新将请求停服并重启，在线玩家可能断开。':'游戏会保持停止，下次启动时验证版本。'
  if(!await StationFeedback.decide('更新插件','更新「'+s.name+'」的插件 '+s.plugin_version+' → '+d.plugin.latest+'？\n'+note))return
  sending.value=true;message.value='';error.value=''
  try{
    const result=await api<{target:string}>(path+'/'+s.id+'/plugin-update',{
      actor:d.actor,digest:d.plugin.digest,current:s.plugin_version,revision:s.revision,credential:s.credential_revision,
      ...(s.mcsm?{panelStamp:s.panel_stamp,boot:s.plugin_boot,resume:s.plugin_online,allowHttp:!!s.panel_http}:{})
    })
    selected.value=s.id
    if(stateFilter.value==='available')stateFilter.value=''
    message.value=s.name+' 已提交更新至 '+result.target+'，请在运行与守护查看进度。'
    await refresh()
  }catch(e){await refresh();error.value=(e as Error).message}finally{sending.value=false}
}
function compareRelease(current?:string|null,latest?:string|null){
  const valid=/^\d{1,9}(?:\.\d{1,9}){2,3}$/
  if(!current||!latest||!valid.test(current)||!valid.test(latest))return null
  const a=current.split('.').map(Number),b=latest.split('.').map(Number)
  for(let i=0;i<4;i++){
    const delta=(a[i]??0)-(b[i]??0)
    if(delta!==0)return Math.sign(delta)
  }
  return 0
}
const pilotName=(id?:string|null)=>active.value.find(s=>s.id===id)?.name||'试用服'
const oldVersion=(s:Item)=>compareRelease(s.plugin_version,data.value?.plugin.latest)===-1
const limited=computed(()=>active.value.filter(s=>s.game_kind==='classified'&&compareRelease(s.plugin_version,minimum.value.trim())===-1))
const unknownVersions=computed(()=>active.value.filter(s=>s.game_kind==='classified'&&compareRelease(s.plugin_version,minimum.value.trim())===null))
const pluginOnly=(s:Item)=>s.deploy_mode==='mcsm'&&!s.node_version&&s.process_owner!=='managed'&&!s.node_service
function releaseStatus(current:string|null|undefined,latest:string|null|undefined,online:boolean){
  if(!current)return '版本未上报'
  if(!online)return '上次回报'
  if(!latest)return '暂无发布包'
  switch(compareRelease(current,latest)){
    case -1:return '有新版'
    case 0:return '已是最新'
    case 1:return '高于发布版'
    default:return '待核对'
  }
}
const downloading=ref(false)
const nodeBusy=(s:Item)=>s.node_job==='queued'||s.node_job==='installing'
const pluginWaiting=(s:Item)=>s.plugin_job==='waiting_stop'&&!s.plugin_verified
const replaced=(s:Item)=>pluginWaiting(s)&&s.process_owner==='managed'&&!s.mcsm&&s.desired_process==='running'&&s.process_status==='running'&&!!s.game_session&&s.plugin_stop_pinned===false
const retryReady=(s:Item)=>replaced(s)&&s.connected&&s.recent&&s.updater_online&&s.process_control_v2&&s.process_ack_revision===s.revision&&!!s.game_pid&&s.players===0&&s.round_state==='waiting'&&!s.center_locked&&!s.maintenance&&!s.restart_paused&&!s.restart_pending&&!nodeBusy(s)
async function retryPlugin(s:Item){
  const d=data.value
  if(!d||!retryReady(s)||sending.value||!await StationFeedback.decide('恢复更新','重新确认「'+s.name+'」当前进程 PID '+s.game_pid+'？空服核验通过后将停服安装插件 '+s.plugin_target+' 并自动开服。'))return
  sending.value=true;error.value='';message.value=''
  try{
    await api(path+'/'+s.id+'/plugin-retry',{actor:d.actor,session:s.game_session,revision:s.revision,credential:s.credential_revision,release:s.plugin_release})
    message.value='已确认当前进程，等待守护完成插件更新。'
    await refresh()
  }catch(e){error.value=(e as Error).message}finally{sending.value=false}
}
const cycling=(s:Item)=>s.restart_pending||nodeBusy(s)&&s.node_resume||pluginWaiting(s)
const nodeMessages:Record<string,string>={
  queued:'更新已下发，等待守护领取',installing:'正在验证并切换版本，等待守护重新连接',
  failed:'升级未完成，请检查签名、目录写入权限和停服状态',
  rollback:'新版启动检查失败，守护已回退',timeout:'更新超时，请核对守护窗口和最新版本回报',
  cancelled:'更新条件发生变化，任务已取消'
}
const supportsNodeUpdate=(s:Item)=>s.node_updater&&s.process_owner==='managed'&&!s.mcsm
const cycleNode=(s:Item)=>s.process_status==='running'&&s.desired_process==='running'
function nodeUpdateHint(s:Item){
  if(s.update_only)return '请先更新游戏插件至最低版本。'
  if(nodeBusy(s)&&s.node_resume&&s.node_job==='queued'&&s.process_status!=='stopped')return '正在停服，确认停止后自动更新守护'
  if(nodeBusy(s))return nodeMessages[s.node_job!]
  if(!s.node_version)return '尚无版本回报，请在守护窗口核对版本。'
  if(!s.connected)return '守护离线，重新连接后核对版本。'
  if(compareRelease(s.node_version,data.value?.nodeLatest)===0&&s.process_owner==='managed')
    return s.node_updater?'支持一键更新，下次发布新版后可在停服时升级。':'尚未启用签名更新。请检查本服的 release.cer 和 server.json 中的 ReleasePublicCert 设置。'
  if(compareRelease(s.node_version,data.value?.nodeLatest)!==-1)return '无需自动更新。'
  if(!s.node_updater||s.process_owner!=='managed')return '此部署方式或版本不支持一键更新，请下载更新包手动替换。'
  if(!data.value?.nodeDigest)return '中心暂无签名更新包。'
  if(s.center_locked||s.restart_pending||['queued','waiting_stop'].includes(s.rollout||'')||s.plugin_job==='installed'&&!s.plugin_verified)return '请等待解锁或其他更新、重启任务结束。'
  if(!s.recent)return '正在等待守护回报进程状态。'
  if(cycleNode(s)){
    if(s.restart_paused||s.maintenance||!s.process_control_v2||s.process_ack_revision!==s.revision||!s.game_session)return '请先确认守护已接管且自动重启未暂停，或停服后更新。'
    if(s.players!==0||s.round_state!=='waiting')return '等待空服且回合处于等待开局时可一键更新。'
    return ''
  }
  if(s.process_status!=='stopped'||s.desired_process!=='stopped')return '请等待游戏停止回报，随后即可在线更新。'
  return ''
}
const canUpgrade=(s:Item)=>compareRelease(s.node_version,data.value?.nodeLatest)===-1&&!nodeUpdateHint(s)
const guardians=computed(()=>active.value.filter(s=>s.game_kind==='classified'&&s.process_owner==='managed'&&!s.mcsm))
const oldNodes=computed(()=>guardians.value.filter(s=>compareRelease(s.node_version,data.value?.nodeLatest)===-1))
const eligibleNodes=computed(()=>oldNodes.value.filter(s=>canUpgrade(s)&&!s.maintenance&&!s.restart_paused))
const nodeResults=ref<string[]>([])
async function showNode(id:string){
  search.value='';stateFilter.value='';chooseServer(id);area.value='runtime'
  await nextTick()
  document.querySelector('.fdetail')?.scrollIntoView({block:'start'})
}
function requestNode(d:Inventory,s:Item,batch=false){
  return api(path+'/'+s.id+'/node-update',{actor:d.actor,current:s.node_version,version:d.nodeLatest,digest:d.nodeDigest,batch,pilot:d.pilot?.node,credential:s.credential_revision,cycle:cycleNode(s),revision:s.revision,session:s.game_session})
}
async function batchNodes(){
  const d=data.value,targets=eligibleNodes.value
  if(!d?.platform||!d.pilot?.node||sending.value||refreshing.value||!targets.length)return
  const plan=targets.map(s=>s.name+' · '+s.id.slice(0,8)+' · '+(cycleNode(s)?'停服更新后自动开服':'保持停服'))
  if(!await StationFeedback.decide('批量更新守护','更新以下 '+targets.length+' 台守护程序至 '+d.nodeLatest+'？更新失败时游戏保持停止。\n\n'+plan.join('\n')))return
  sending.value=true;error.value='';message.value='';nodeResults.value=[]
  let count=0
  try{
    for(const s of targets){
      try{await requestNode(d,s,true);count++}
      catch(e){
        nodeResults.value.push(s.name+' · '+(e as Error).message)
        break
      }
    }
    message.value='守护更新已提交 '+count+' / '+targets.length+' 台。请在守护版本管理中查看安装回报。'
    await refresh()
  }finally{sending.value=false}
}
async function updateNode(s:Item){
  const d=data.value
  if(!d||sending.value||!canUpgrade(s))return
  const cycle=cycleNode(s)
  if(!await StationFeedback.decide('更新守护','更新「'+s.name+'」守护至 '+d.nodeLatest+'？'+(cycle?'将短暂停服，验证新版本后自动开服。失败时保持停服。':'游戏将保持停止。')))return
  sending.value=true;error.value='';message.value=''
  try{
    await requestNode(d,s)
    await refresh()
  }catch(e){error.value=(e as Error).message}finally{sending.value=false}
}
async function downloadRelease(kind:'plugin'|'node'){
  const d=data.value
  if(!d?.platform||downloading.value)return
  const version=kind==='plugin'?d.plugin.latest:d.nodeLatest
  const digest=kind==='plugin'?d.plugin.digest:d.nodeDigest
  if(!version||!digest)return
  downloading.value=true;error.value='';message.value=''
  try{
    const response=await fetch(path+'/update-package',{
      method:'POST',headers:{'Content-Type':'application/json','X-Station-Workspace':'1'},
      body:JSON.stringify({actor:d.actor,kind,version,digest}),signal:AbortSignal.timeout(90000)
    })
    if(!response.ok||!response.headers.get('content-type')?.includes('application/zip'))
      throw Error((await response.json().catch(()=>null))?.error||'下载失败，请刷新后重试')
    const url=URL.createObjectURL(await response.blob())
    const link=document.createElement('a')
    link.href=url;link.download='Station-'+kind+'-'+version+'.zip';link.click()
    setTimeout(()=>URL.revokeObjectURL(url),60000)
    message.value='已请求下载 '+version+' 更新包。包内不含服务器凭据。'
  }catch(e){error.value=(e as Error).message}finally{downloading.value=false}
}
async function downloadNode(s:Item){
  const d=data.value
  if(!d?.nodeLatest||downloading.value)return
  downloading.value=true
  error.value=''
  try{
    const response=await fetch('/workspace/admin/v2/fleet/'+s.id+'/node-package',{
      method:'POST',headers:{'Content-Type':'application/json','X-Station-Workspace':'1'},
      body:JSON.stringify({actor:d.actor,version:d.nodeLatest}),signal:AbortSignal.timeout(90000)
    })
    if(!response.ok||!response.headers.get('content-type')?.includes('application/zip'))
      throw Error((await response.json().catch(()=>null))?.error||'守护更新包下载失败，请刷新后重试')
    const url=URL.createObjectURL(await response.blob())
    const link=document.createElement('a')
    link.href=url;link.download='Station-Node-'+d.nodeLatest+'.zip';link.click()
    setTimeout(()=>URL.revokeObjectURL(url),60000)
    message.value='已请求下载守护 '+d.nodeLatest+'。请按包内说明手动替换，启动后在这里核对版本。'
  }catch(e){error.value=(e as Error).message}finally{downloading.value=false}
}
function progress(s:Item){
  if(!s.plugin_target)return ''
  if(s.plugin_verified)return '已验证 '+s.plugin_target
  if(s.process_owner==='platform')return '请在面板替换插件并重启'
  if(pluginWaiting(s)){
    if(!s.connected||!s.recent)return '等待守护回报进程状态'
    if(s.center_locked||s.maintenance)return '已锁定或维护中，更新暂停'
    if(!s.updater_online)return '等待守护恢复更新轮询'
    if(s.process_status==='stopped')return '游戏已停止，等待插件安装回执'
    if(s.restart_paused)return '自动重启已暂停'
    if(replaced(s))return retryReady(s)?'进程已更换，请重新确认更新':'进程已更换，等待空服及最新回报后可重新确认'
    if(s.process_status==='stop_requires_operator')return '正常停服超时，等待核验空服和原进程'
    if(s.process_status==='stopping')return '正在停止原进程'
    if(s.players!==0||!['waiting','started'].includes(s.round_state||''))return '已验签，等待最新空服名单'
    return '已验签，等待守护停服'
  }
  const labels:Record<string,string>={waiting_stop:'已验签，等待游戏停止',queued:'等待节点验签',installed:'已安装，等待新版回报',invalid_signature:'签名不符，请检查公钥',error:'替换失败，请检查节点日志',auto_rolled_back:'启动失败，已自动回滚',no_backup:'缺少备份，请检查节点',paused:'已暂停',cancelled:'任务已取消'}
  return s.plugin_job?labels[s.plugin_job]||s.plugin_job:!s.connected?'等待节点重连':!s.updater_seen||Date.now()-Date.parse(s.updater_seen)>30000?'未收到更新轮询，请检查公钥和守护配置':'等待节点领取'
}
async function pushPlugin(action:'minimum'|'single'|'all',target?:Item){
  const d=data.value
  if(!d?.platform||sending.value)return
  const label=target?target.name+' · '+target.id.slice(0,8):'全站 Classified Site（包括未显示的服）'
  const what=action==='minimum'?(minimum.value.trim()?'最低版本设为 '+minimum.value.trim()+'，低于要求的服'+(d.plugin.latest?'将更新至 '+d.plugin.latest:'需手动更新，当前缺少有效签名包'):'关闭最低要求，已经投递的任务将继续执行'):'强制更新至 '+d.plugin.latest
  if(!await StationFeedback.decide(action==='minimum'?'保存版本要求':'下发更新',label+'\n'+what+'。\n'+(action==='minimum'?'最低版本要求也适用于外部托管服，未达标的服仅保留插件更新入口。':'跳过外部托管服。')+'守护服验签后等待空服，正常停止超时会再次核验空服并结束原进程。确认继续？'))return
  sending.value=true;message.value='';error.value=''
  try{
    const result=await api<{pending:number;manual:number;current:number;skipped:number}>(path+'/plugin-policy',{
      action,server:target?.id,pilot:d.pilot?.plugin,actor:d.actor,digest:d.plugin.digest,revision:d.plugin.revision,minimum:minimum.value.trim()
    })
    message.value=(action==='minimum'?'版本要求已保存。':'更新检查完成。')+'待节点处理 '+result.pending+'，外部托管 '+result.manual+'，已达标 '+result.current+'，跳过 '+result.skipped+'。'
    await refresh()
  }catch(e){error.value=(e as Error).message}finally{sending.value=false}
}
let timer:number
async function refresh(){
  if(refreshing.value||dialog.value?.open||StationFeedback.pending)return
  refreshing.value=true
  try{
    const next=await api<Inventory>(path).catch(async err=>{
      if(!(err instanceof ApiError)||err.status!==0)throw err
      await new Promise(resolve=>setTimeout(resolve,500))
      return api<Inventory>(path)
    })
    if(dialog.value?.open||StationFeedback.pending)return
    if(data.value&&(next.actor!==data.value.actor||next.role!==data.value.role)){data.value=undefined;error.value='登录身份已切换，请重新确认操作范围。';return}
    if(editRevision.value!==next.plugin.revision){minimum.value=next.plugin.minimum||'';editRevision.value=next.plugin.revision}
    if(!data.value&&selected.value&&!next.rows.some(s=>s.id===selected.value&&!s.retired_at)){
      message.value='该逻辑服已移除或不在授权范围内，请重新选择。'
    }
    data.value=next
    error.value=''
    updated.value=new Date().toLocaleTimeString('zh-CN',{hour12:false})
  }catch(e){error.value=(e as Error).message;data.value=undefined}
  finally{refreshing.value=false}
}
onMounted(()=>{refresh();timer=window.setInterval(()=>{if(!document.hidden&&!busy.value&&!sending.value)refresh()},10000)})
onUnmounted(()=>clearInterval(timer))
function switchList(value:boolean){bin.value=value;stateFilter.value='';search.value='';selected.value='';message.value=''}
async function copyOpsLink(){
  const link=location.origin+'/workspace.html?login=platform'
  try{await navigator.clipboard.writeText(link);StationFeedback.toast('运维登录链接已复制')}catch{await StationFeedback.decide('复制运维登录链接',link,'copy')}
}
const draftChanged=ref(false)
async function cancelFleet(){
  const el=dialog.value
  if(!el||busy.value||StationFeedback.pending)return
  if(!draftChanged.value||await StationFeedback.decide('放弃修改','关闭后将丢失本次未保存的更改。','discard'))el.close()
}
function open(action:string,grant?:Grant){
  mode.value=action;target.value=action==='create'?undefined:row.value
  request.value=crypto.randomUUID();issue.value='';entry.value='';message.value='';confirmed.value=false
  level.value=grant?.duty||'observer';decision.value='reject';account.value=grant?.account_id||''
  accounts.value=grant?[{id:grant.account_id,name:grant.name,email:''}]:[]
  const s=target.value
  hosting.value=s?.deploy_mode||(s?.mcsm?'mcsm':s?.process_owner==='platform'?'platform':'managed')
  port.value=s?.deploy_port??s?.package_port??undefined;destination.value='';game.value='classified'
  if(action==='rename')entry.value=target.value!.name
  draftChanged.value=false;dialog.value?.showModal()
}
async function find(){
  issue.value='';busy.value=true
  try{
    const result=await api<{accounts:Account[]}>('/workspace/admin/accounts?role=&status=&page=0&q='+encodeURIComponent(entry.value.trim()))
    accounts.value=result.accounts.filter(a=>a.id!==data.value?.actor); account.value=''
    if(!accounts.value.length)issue.value='未找到其他账号'
  }catch(e){issue.value=(e as Error).message}finally{busy.value=false}
}
async function download(s:Item){
  const filesOnly=mode.value==='files'
  const body=filesOnly?{serverId:s.id,filesOnly}:{serverId:s.id,reissue:true,revision:s.credential_revision,deployRevision:s.deploy_revision,
    instance:s.game_kind==='classified'?{gameRoot:entry.value.trim(),mode:hosting.value,gamePort:port.value}:undefined}
  const response=await fetch('/workspace/admin/package',{method:'POST',headers:{'Content-Type':'application/json','X-Station-Workspace':'1'},body:JSON.stringify(body),signal:AbortSignal.timeout(90000)})
  if(!response.ok)throw Error((await response.json().catch(()=>null))?.error||'下载失败，请刷新后检查凭据状态')
  const url=URL.createObjectURL(await response.blob())
  const link=document.createElement('a')
  link.href=url;link.download=(filesOnly?'仅更新':s.game_kind==='classified'?deploymentNames[hosting.value]:'完整部署')+'-'+s.id+'.zip';link.click()
  setTimeout(()=>URL.revokeObjectURL(url),60000)
}
async function submit(){
  if(busy.value||!data.value)return
  const s=target.value,action=mode.value
  busy.value=true;issue.value=''
  try{
    if(action==='team'){busy.value=false;await saveTeam();return}
    if(action==='create'){
      await api('/workspace/admin/server',{serverId:request.value,name:entry.value.trim(),game:game.value,workspace:destination.value})
      switchList(false);selected.value=request.value;message.value=data.value.platform?'已为服主创建逻辑服。待服主接入后再结束维护。':'已创建。下载插件和守护程序后，按包内说明接入。'
    }else if(s){
      if(action==='rename'){
        await api('/workspace/admin/server/'+s.id+'/name',{name:entry.value.trim(),previousName:s.name})
        message.value='服名已保存'
      }else if(action==='deploy'||action==='setup'){
        if(!port.value||!Number.isInteger(port.value)||port.value<1||port.value>65535)throw Error('请填写 config.ini 中的游戏服 UDP 端口（1–65535）。')
        const endpoint='/workspace/admin/server/'+s.id
        const saved=await api<{revision:number}>(endpoint+'/deployment',{mode:hosting.value,gamePort:port.value,deployRevision:s.deploy_revision})
        s.deploy_revision=saved.revision;s.deploy_mode=hosting.value;s.deploy_port=port.value
        message.value='已保存「'+deploymentNames[hosting.value]+'」，当前连接保持不变。请停服后按新方式部署。'
        if(action==='setup'){
          const response=await fetch(endpoint+'/installer',{method:'POST',headers:{'Content-Type':'application/json','X-Station-Workspace':'1'},body:JSON.stringify({deployRevision:saved.revision}),signal:AbortSignal.timeout(30000)})
          if(!response.ok)throw Error((await response.json().catch(()=>null))?.error||'安装器下载失败，请刷新后重试。')
          const url=URL.createObjectURL(await response.blob()),link=document.createElement('a')
          link.href=url;link.download='站点安装器-'+deploymentNames[hosting.value]+'-'+s.id.slice(0,8)+'.exe';link.click()
          setTimeout(()=>URL.revokeObjectURL(url),60000)
          message.value='请在 30 分钟内将安装器放到游戏根目录，以管理员身份运行。成功后安装器自动移入回收站。'
        }
      }else if(action==='install'||action==='files'){
        await download(s);message.value=action==='files'?'已请求下载更新文件。请保留原配置和启动脚本。':'已请求浏览器保存安装包。请妥善保管本服凭据。'
      }else{
        await api(path+'/'+s.id,{action,actor:data.value.actor,session:s.game_session,revision:s.revision,everConnected:s.ever_connected,credentialRevision:s.credential_revision,requestId:request.value,
          destination:destination.value,account:account.value,duty:level.value,appeal:s.appeal,description:entry.value.trim(),decision:decision.value,comment:entry.value.trim(),unknown:confirmed.value})
        if(action==='restore'){switchList(false);selected.value=s.id}
        message.value='「'+s.name+'」'+titles[action]+'已由中心受理。'+(['remove','detach'].includes(action)?'可前往回收站查看。':action==='restore'?'请重新下载接入包并检查维护状态。':'进程结果以节点回报为准。')
      }
    }
    dialog.value?.close();await refresh()
  }catch(e){
    issue.value=(e as Error).message
    if(e instanceof ApiError&&[401,403,409].includes(e.status))issue.value+=' 请关闭并刷新。'
  }finally{busy.value=false}
}
</script>
<style scoped>
.checklist{margin-block:.75rem;min-width:0;overflow-wrap:anywhere}
.checklist summary{font-weight:600;cursor:pointer;padding-block:.5rem}
.checklist dl{margin:.5rem 0;display:grid;gap:.55rem 1rem;grid-template-columns:minmax(5.8rem,auto) minmax(0,1fr);font-size:.9rem}
.checklist dt{opacity:.8}
.checklist dd{margin:0}
.checklist button{margin-block:.5rem}
@media(max-width:470px){.checklist dl{grid-template-columns:minmax(0,1fr);gap:.1rem}.checklist dt{margin-top:.5rem}}
.releaseBox{display:grid;gap:.75rem;margin:1rem 0}
.releaseBox h2{margin:0}
@media(max-width:640px){.releaseBox>.fline>.fexpand{flex-basis:100%}}
.nodeRoster summary{cursor:pointer;font-weight:600}
.nodeRoster .fline{margin-top:.7rem;padding-top:.7rem;border-top:1px solid var(--line,#8192a644)}
.nodeRoster .fexpand{min-width:min(100%,14rem);overflow-wrap:anywhere}
.nodeRoster small{display:block}
.releaseBox input{width:min(100%,13rem);min-width:0}
.releaseRow{padding:1rem;background:#f2f7f5;border-radius:12px;display:grid;gap:.5rem;min-width:0;overflow-wrap:anywhere}
.releasePart{display:grid;gap:.4rem;min-width:0}
.releasePart+.releasePart{border-top:1px solid var(--border,#cad8da);padding-top:.8rem;margin-top:.3rem}
.releaseHeading{display:flex;align-items:center;gap:.5rem;flex-wrap:wrap}
.releaseHeading span{font-size:.82rem;font-weight:600;border:1px solid currentColor;border-radius:1rem;padding:.1rem .55rem}
.releasePart summary{cursor:pointer;font-size:.9rem;padding-block:.3rem}
.releasePart small{line-height:1.6}
.releasePart button{justify-self:start;max-width:100%;white-space:normal}
.releaseFlag{color:#95531a;font-weight:700}
.fitems .offerLine{display:flex;align-items:center;gap:4px}
.offerLine>button:first-child{flex:1;min-width:0}
.fitems .offerAction{width:auto;flex:none;padding:9px;font-size:13px}
</style>
<template>
<div class="fleet">
  <div class="fbar"><a href="/workspace.html"><ArrowLeft/>返回工作台</a><b>CNKD　/　服务器节点</b><span>{{data?.name}}</span></div>
  <div class="fbody">
    <div class="fline"><div class="fexpand"><h1>{{inDesk?(area==='files'?'文件管理':'进程管理'):owner?'我的服务器':'服务器控制台'}}</h1><small>{{data?.platform?'全站范围':owner?'当前服主空间':'中心授权范围'}} · {{updated?'上次刷新 '+updated:'正在读取'}}</small></div>
      <button :disabled="refreshing" @click="refresh"><RefreshCw/>刷新</button>
      <button v-if="!inDesk&&(owner||data?.platform)" id="createFleet" class="primary" @click="open('create')"><Plus/>创建逻辑服</button></div>
    <p v-if="error" role="alert">{{error}}</p><p v-if="message" role="status">{{message}}</p>
    <div class="fleet-metrics" v-if="data&&!inDesk" aria-label="服务器快速筛选">
      <button v-for="metric in fleetFilters" :key="metric.key" :aria-pressed="!bin&&stateFilter===metric.key&&!search" @click="showFilter(metric.key)">
        <span>{{metric.label}}</span><strong>{{metric.value}}</strong>
      </button>
    </div>
    <section v-if="data?.platform&&!bin&&!inDesk" class="fbox releaseBox">
      <div class="fline">
        <div class="fexpand"><h2>插件版本管理</h2><small>Classified Site · {{data.plugin.latest?'签名版本 '+data.plugin.latest:'缺少有效签名包'}} · 最低要求 {{data.plugin.minimum||'未开启'}}</small></div>
        <button v-if="pending" @click="search='';stateFilter='updates'">待更新 {{pending}} 服</button>
        <button id="pluginPackage" :disabled="downloading||!data.plugin.digest" @click="downloadRelease('plugin')">下载插件更新包</button>
        <button class="danger" id="forceAll" :disabled="sending||refreshing||!data.plugin.latest||!data.pilot?.plugin" @click="pushPlugin('all')">批量更新游戏插件</button>
      </div>
      <div class="fline">
        <label for="pluginMinimum">最低插件版本</label>
        <input id="pluginMinimum" v-model="minimum" maxlength="32" placeholder="留空关闭最低要求">
        <button :disabled="sending||minimum.trim()===(data.plugin.minimum||'')" @click="pushPlugin('minimum')">保存并执行</button>
      </div>
      <div v-if="minimum.trim()&&minimum.trim()!==(data.plugin.minimum||'')" aria-live="polite">
        <small v-if="compareRelease(minimum.trim(),minimum.trim())!==0">请填写三段或四段数字版本号。</small>
        <template v-else>
          <strong>低于要求 {{limited.length}} 服</strong>
          <small v-if="limited.length">{{ limited.map(s=>s.name).join('、') }}</small>
          <small v-if="unknownVersions.length">版本待核对 {{unknownVersions.length}} 服 · {{ unknownVersions.map(s=>s.name).join('、') }}</small>
        </template>
      </div>
      <small v-if="data.pilot?.plugin">插件试用已验版 · {{pilotName(data.pilot.plugin)}}</small>
      <small v-else>批量更新前，请在下方选择一台独立守护服，单独更新插件，等待重新启动并验版。</small>
      <small>批量更新仅处理节点守护的旧版服。外部托管服由服主手动替换，或绑定 MCSManager 后单独更新。两种接入方式均须达到最低版本。未达标的服仅开放插件更新。</small>
    </section>
    <section v-if="data?.platform&&!bin&&!inDesk" class="fbox releaseBox">
      <div class="fline">
        <div class="fexpand"><h2>守护版本管理</h2>
          <small>{{data.nodeLatest&&data.nodeDigest?'签名版本 '+data.nodeLatest:'暂无签名更新包'}} · 在用 {{guardians.length}} 台 · 旧版 {{oldNodes.length}} 台 · 更新中 {{guardians.filter(nodeBusy).length}} 台</small>
        </div>
        <button id="nodePackage" :disabled="downloading||!data.nodeDigest" @click="downloadRelease('node')">下载守护更新包</button>
        <button id="batchNodes" :disabled="sending||refreshing||!eligibleNodes.length||!data.pilot?.node" @click="batchNodes">批量更新守护程序（{{eligibleNodes.length}}）</button>
      </div>
      <small v-if="data.pilot?.node">守护试用已验版 · {{pilotName(data.pilot.node)}}</small>
      <small v-else>批量更新前，请在下方选一台守护服，单独更新守护并等待验版。</small>
      <small>仅更新在线且支持签名升级的旧版守护。空服等待开局时可自动停服并恢复，已停服的保持停止。跳过外部托管、维护、暂停和任务冲突的服。</small>
      <div v-if="nodeResults.length" role="alert"><small v-for="result in nodeResults" :key="result">{{result}}</small></div>
      <details v-if="guardians.length" class="nodeRoster">
        <summary>查看各服版本与更新进度</summary>
        <div v-for="s in guardians" :key="s.id" class="fline">
          <div class="fexpand"><strong>{{s.name}} · {{s.node_version||'版本未上报'}}</strong>
            <small>{{nodeBusy(s)?'更新至 '+s.node_target:releaseStatus(s.node_version,data.nodeLatest,s.connected)}} · {{nodeUpdateHint(s)||(cycleNode(s)?'可停服更新并恢复':'可在停服状态更新')}}</small>
            <small v-if="!nodeBusy(s)&&nodeMessages[s.node_job||'']&&s.node_target!==s.node_version" class="releaseFlag">{{nodeMessages[s.node_job||'']}}</small>
          </div>
          <button v-if="canUpgrade(s)" :disabled="sending||refreshing" @click="updateNode(s)">更新守护</button>
          <button @click="showNode(s.id)">查看详情</button>
        </div>
      </details>
    </section>
    <div v-if="data?.platform&&!inDesk" class="fteams fline">
      <button @click="editTeam()" id="newOpsTeam"><Plus/>新建运维组</button>
      <button v-for="t in data.teams" :key="t.id" @click="editTeam(t)">{{t.name}} · {{duties[t.duty]}} · {{t.members.length}} 人 / {{t.servers.length}} 服</button>
    </div>
    <div v-if="data" class="flayout">
      <div class="fbox fside">
        <div class="ftabs"><button :aria-pressed="!bin" @click="switchList(false)">在用 {{active.length}}</button>
          <button id="fleetBin" :aria-pressed="bin" @click="switchList(true)"><Trash2/>回收站 {{rows.length-active.length}}</button></div>
        <label class="fsearch"><Search/><input type="search" v-model="search" placeholder="服名、主机、空间、版本或 ID" aria-label="筛选服务器"></label>
        <select v-if="!bin" v-model="stateFilter" aria-label="状态筛选" class="fselect">
          <option value="">全部状态</option><option value="attention">需要关注（{{active.filter(attention).length}}）</option>
          <option v-if="owner" value="available">可一键更新（{{available}}）</option>
          <option value="waiting">待接入</option><option value="locked">中心锁定</option><option value="pending">复核待办</option>
          <option value="updates">插件待更新（{{pending}}）</option><option value="sync">策略同步中</option><option value="managed">节点守护</option><option value="platform">云面板托管</option>
        </select>
        <div class="fitems">
          <div v-for="s in list" :key="s.id" class="offerLine">
          <button :aria-pressed="row?.id===s.id" @click="chooseServer(s.id)">
            <span class="fexpand">{{s.name}}<small>{{s.workspace||'未分配空间'}} · {{s.host||'未分配主机'}}</small><small v-if="!bin&&s.update_only" class="releaseFlag">仅限更新 · 最低 {{data.plugin.minimum}}</small><small v-else-if="!bin&&needsUpdate(s)" class="releaseFlag">更新至 {{s.plugin_target}} · {{progress(s)}}</small></span>
            <span v-if="!s.offer?.ready" class="fstate" :class="{good:s.connected&&s.plugin_online&&!attention(s),warn:!bin&&(s.center_locked||attention(s))}">{{s.center_locked?'中心锁定':status(s)}}</span></button>
            <button v-if="owner&&s.offer?.ready" class="primary offerAction" :disabled="sending||refreshing" :title="s.name+' · '+s.plugin_version+' → '+data.plugin.latest" @click="ownerUpdate(s)">一键更新</button>
          </div>
          <p v-if="!list.length">{{search?'没有匹配记录':bin?'回收站为空':'暂无逻辑服'}}</p>
        </div>
      </div>
      <div v-if="!row" class="fbox fleet-empty"><h2>未选择逻辑服</h2><p>{{list.length?'请选择一台有权限的逻辑服。':'当前条件下没有逻辑服。'}}</p><button @click="switchList(bin)">重置筛选</button></div>
      <div v-if="row" class="fbox fdetail" :key="row.id">
        <div class="fline"><div class="fexpand"><h2 id="fleetName">{{row.name}}</h2><small>{{row.id}}</small></div><b>{{duties[row.duty]}}</b></div>
        <p v-if="row.update_only&&!bin" role="alert">插件最低要求 {{data.plugin.minimum}}，本服{{row.plugin_version?'当前为 '+row.plugin_version:'尚未上报版本'}}。请先更新插件，收到达标版本回报后自动恢复管理功能。</p>
        <div v-if="!row.update_only" class="fstats">
          <div>游戏状态<strong>{{status(row)}}</strong></div>
          <div>在线人数<strong>{{row.players??'未知'}}</strong></div>
          <div>启停归属<strong>{{row.mcsm?'MCSM':row.process_owner==='managed'?'节点守护':row.process_owner?'外部托管':'未回报'}}</strong></div>
          <div>中心目标<strong>{{row.center_locked?'锁定停服':row.maintenance?'维护中':row.mcsm?'由面板管理':row.process_owner==='platform'||row.deploy_mode==='mcsm'?'外部控制':row.restart_pending?'等待停服后重启':row.restart_paused?'自动重启已暂停':row.desired_process==='running'?'运行':'停止'}}</strong></div>
        </div>
        <small v-if="!bin">节点{{row.connected?'在线':row.ever_connected?'离线':'未接入'}}　 · 　插件 {{row.plugin_version||'版本未知'}}　{{row.plugin_online?'回报正常':row.plugin_seen?'最后回报 '+time(row.plugin_seen):'未回报'}}</small>
        <small>{{row.game_kind==='classified'?'Classified Site':'SCP SL'}} · {{row.package_port?'游戏服登记端口 UDP '+row.package_port:'游戏端口未登记'}}<template v-if="!bin&&row.connected&&managed(row)&&row.game_pid"> · 进程 PID {{row.game_pid}}</template></small>
        <button v-if="data.platform&&row.update_only&&!bin" @click="open(row.center_locked?'unlock':'lock')">{{row.center_locked?'解除锁定':'中心锁定'}}</button>
        <p v-if="row.startup_hint" role="status" class="releaseRow">启动检查 · {{row.startup_hint}}</p>
        <p v-if="readiness(row)?.warning" role="status" class="releaseRow">{{readiness(row)?.warning}}</p>
        <div v-if="!bin&&!row.update_only" class="segment fleet-areas" aria-label="当前服务器操作">
          <button :aria-pressed="area==='runtime'" @click="area='runtime'">运行与守护</button>
          <template v-if="owner||data.platform">
            <button :aria-pressed="area==='process'" @click="area='process'">进程管理</button>
            <button :aria-pressed="area==='files'" @click="area='files'">文件管理</button>
          </template>
          <button v-if="owner" :aria-pressed="area==='install'" @click="area='install'">安装与接入</button>
          <button :aria-pressed="area==='access'" @click="area='access'">管控与移除</button>
        </div>
        <template v-if="bin">
          <h3>移除于 {{time(row.retired_at)}}</h3>
          <p v-if="row.successor_id">此服已移交。原空间保留历史与审计。</p>
          <template v-else>
          <p>历史与审计保留。恢复后需重新接入和分配权限组，游戏保持维护状态。</p>
          <button id="restoreFleet" v-if="canManage||(owner&&!row.removed_by_center&&!row.center_locked&&data.actor===row.retired_by&&Date.now()-Date.parse(row.retired_at)<2592000000)" class="primary" @click="open('restore')">恢复逻辑服</button>
          <p v-else>超过 30 天或由中心移除的逻辑服，请联系中心主管恢复。</p></template>
        </template>
        <template v-else>
          <small v-if="row.deploy_mode==='mcsm'">插件心跳　{{row.last_poll?time(row.last_poll):'未收到'}} · {{row.mcsm?'已绑定 MCSManager':'外部面板管理进程'}}</small>
          <small v-else>节点心跳　{{row.last_poll?time(row.last_poll):'未收到'}}　 · 　进程回报　{{row.process_reported_at?time(row.process_reported_at):'未收到'}}</small>
          <div class="releaseRow" v-if="row.game_kind==='classified'&&(area==='runtime'||row.update_only)" :key="row.id">
            <div class="releasePart">
            <div class="fline">
              <div class="fexpand releaseHeading"><strong>游戏插件 {{row.plugin_version}}</strong>
                <span id="pluginStatus">{{releaseStatus(row.plugin_version,data.plugin.latest,row.plugin_online)}}</span>
              </div>
              <button v-if="owner&&row.offer?.ready" class="primary" :disabled="sending||refreshing" @click="ownerUpdate(row)">一键更新插件</button>
              <button v-if="(data.platform||owner)&&replaced(row)" id="retryPlugin" :disabled="sending||refreshing||!retryReady(row)" @click="retryPlugin(row)">重新确认更新</button>
              <button v-else-if="data.platform&&row.process_owner==='managed'&&!row.mcsm&&oldVersion(row)" id="forceSingle" :disabled="sending||row.center_locked||row.maintenance||row.restart_pending||cycling(row)" @click="pushPlugin('single',row)">更新插件</button>
            </div>
            <small v-if="data.plugin.latest&&compareRelease(row.plugin_version,data.plugin.latest)!==0">发布版 {{data.plugin.latest}}</small>
            <small v-else-if="!data.plugin.latest">中心暂无已签名的插件包</small>
            <small v-if="row.mcsm&&row.panel_detail" role="status" :class="{releaseFlag:['attention','failed','restored'].includes(row.panel_phase||'')}">MCSManager · {{row.panel_detail}}</small>
            <small v-if="row.mcsm&&row.offer&&!row.panel_busy">{{row.offer.hint}}</small>
            <small v-else-if="!row.mcsm&&row.offer&&!needsUpdate(row)">{{row.offer.ready?'发现签名新版本，安装前会自动备份当前插件。':row.offer.hint}}</small>
            <small v-else-if="row.plugin_target">{{progress(row)}}</small>
            <details class="checklist" v-if="preflight&&(data.platform||owner)&&!row.update_only">
              <summary>更新前检查与诊断</summary>
              <dl>
                <template v-for="(value,label) in preflight" :key="label"><dt>{{label}}</dt><dd>{{value}}</dd></template>
              </dl>
              <small>仅保存上方内容。执行更新时中心会重新核对条件。</small>
              <button type="button" @click="savePlan">下载诊断记录</button>
            </details>
            <small v-if="!row.update_only&&needsUpdate(row)&&row.plugin_source!=='owner'">等待新版回报期间，实时游戏指令受限。</small>
            <button v-if="owner&&!row.panel_busy&&!row.offer?.ready&&(row.update_only||needsUpdate(row)||row.offer&&(row.mcsm||row.process_owner==='platform'))" @click="open('files')">下载插件更新文件</button>
            </div>
            <small v-if="pluginOnly(row)" class="releasePart">仅插件直连，无需安装守护程序。</small>
            <div v-else-if="!row.update_only" class="releasePart">
              <div class="fline">
                <div class="fexpand releaseHeading"><strong>守护程序 {{row.node_version}}</strong>
                  <span id="nodeStatus">{{nodeBusy(row)?'更新中':releaseStatus(row.node_version,data.nodeLatest,row.connected)}}</span>
                </div>
                <button v-if="(owner||data.platform)&&supportsNodeUpdate(row)&&compareRelease(row.node_version,data.nodeLatest)===-1" id="upgradeNode" class="primary" :disabled="!canUpgrade(row)||sending||refreshing" @click="updateNode(row)">{{nodeBusy(row)?'更新中…':'一键更新守护'}}</button>
              </div>
              <small v-if="!row.ever_connected">{{owner?'首次部署请打开「安装与接入」。':'等待服主完成首次部署。'}}</small>
              <template v-else>
                <small v-if="nodeUpdateHint(row)" aria-live="polite">{{nodeUpdateHint(row)}}</small>
                <small v-if="!nodeBusy(row)&&nodeMessages[row.node_job||'']&&row.node_target!==row.node_version" class="releaseFlag">{{nodeMessages[row.node_job||'']}}</small>
                <small v-if="!data.nodeLatest">中心暂无守护更新包</small>
                <small v-else-if="canUpgrade(row)||nodeBusy(row)">目标版本 {{data.nodeLatest}} · {{nodeBusy(row)?row.node_resume?'验证成功后自动开服':'游戏保持停止':cycleNode(row)?'自动停服、更新并恢复运行':'更新后保持停服'}}</small>
                <small v-if="row.node_job==='verified'&&row.node_target===row.node_version">更新成功，已核对守护版本 {{row.node_version}}</small>
                <details v-if="(owner||data.platform)&&data.nodeLatest&&!nodeBusy(row)&&(compareRelease(row.node_version,data.nodeLatest)??-1)<0">
                  <summary>{{supportsNodeUpdate(row)?'备用方式 · 手动更新':'手动更新守护'}} {{data.nodeLatest}}</summary>
                  <button id="downloadNode" :disabled="downloading" @click="downloadNode(row)">{{downloading?'下载中…':'下载守护更新包'}}</button>
                  <small>更新插件不会更新守护。安排停服后退出本服守护或停止对应服务，备份后替换 Station 目录中的两个文件。保留原配置和凭据，重新启动守护后在这里核对版本。</small>
                </details>
              </template>
            </div>
          </div>
          <template v-if="!row.update_only">
          <section v-show="area==='runtime'||area==='process'">
          <h3>{{area==='process'?'进程管理':'进程控制'}}</h3>
          <div v-if="area==='process'&&!row.mcsm" class="process-facts">
            <span>游戏进程 <b>{{row.mcsm?'见面板回报':row.game_pid?'PID '+row.game_pid:'未回报'}}</b></span>
            <span>守护 <b>{{row.node_version||'未接入'}}</b></span>
            <span>状态 <b>{{labels[row.process_status]||row.process_status||'外部托管'}}</b></span>
          </div>
          <div v-if="managed(row)&&!row.mcsm&&row.process_status==='untracked_process'" class="releaseRow">
            <strong>当前游戏未由守护程序启动，或节点无法确认进程归属。</strong>
            <span>中心目标只控制守护启动的游戏。现有进程不会被强制结束，也不会再开一个游戏。</span>
            <span v-if="row.desired_process==='running'">已要求运行。请关闭其他面板的自动拉起，在原启动窗口正常停服，保留节点窗口。若提示频繁崩溃，请先核查启动日志。</span>
            <span v-else>如需网页启停，请先关闭其他面板的自动拉起，点击下方接管按钮，再从原启动窗口正常停服。保留节点窗口。</span>
            <div class="fline" v-if="!row.center_locked&&!row.maintenance&&(owner||data.platform)">
              <button v-if="row.desired_process!=='running'||row.restart_paused" id="handoverFleet" class="primary" :disabled="busy||!row.process_control_v2||row.process_ack_revision!==row.revision||!!row.game_session||row.restart_pending" @click="open('handover')">{{titles.handover}}</button>
              <button v-else @click="open('stop')">取消自动启动</button>
              <button v-if="owner" @click="open('deploy')">更改部署方式</button>
            </div>
          </div>
          <p v-else-if="pluginWaiting(row)&&row.process_owner==='managed'" role="status">{{progress(row)}}</p>
          <p v-else-if="managed(row)&&cycling(row)&&['running','stopping','stop_requires_operator'].includes(row.process_status)" role="status">
            {{row.players!==0?'等待最新空服名单，暂不自动结束进程。':row.process_status==='stop_requires_operator'?'正常停服超时，正在复核空服状态和原进程。若长时间无变化，请检查游戏心跳及进程是否已更换。':'正在自动停服，请等待任务完成。'}}
          </p>
          <p v-else-if="fault(row)" role="alert">{{status(row)}}。{{row.process_status==='restart_limit'?'请先检查本机日志和启动参数，再解除故障。':row.process_status==='stop_requires_operator'?'游戏未响应正常停止请求，请确认后选择一键停服。':'请检查游戏进程与守护程序的归属，确认本机状态。'}}</p>
          <p v-if="row.center_locked" role="alert">中心已锁定，服主和成员无法查看或操作此服。请核对实际停服状态。</p>
          <p v-else-if="row.duty==='observer'">当前仅有查看权限。</p>
          <div v-else-if="row.maintenance"><button @click="open('end')">结束维护</button></div>
          <p v-else-if="row.mcsm">控制范围仅限已分配的 MCSM 实例。实际进程状态见下方实例回报。</p>
          <p v-else-if="managed(row)&&row.process_status==='untracked_process'">若继续使用云面板启停，请在「安装与接入」选择云面板模式并按说明重新部署。</p>
          <p v-else-if="!managed(row)">{{row.process_owner==='platform'?'由云平台启动，可在进程管理绑定 MCSManager。':row.ever_connected?'等待新的守护回报，暂不可操作。':'先安装插件和守护程序，选择由节点守护启停后可在此控制游戏。'}}</p>
          <div v-else class="fline">
            <button v-if="row.process_status==='stopped'&&!row.restart_pending" :disabled="nodeBusy(row)||sending" class="primary" @click="open('start')">启动游戏</button>
            <button v-if="row.process_status==='restart_limit'" @click="open('reset')">解除故障并启动</button>
            <template v-if="row.process_status==='running'&&!row.restart_pending">
              <button :disabled="!row.process_control_v2" @click="open(row.restart_paused?'resume':'pause')">{{row.restart_paused?'恢复':'暂停'}}自动重启</button>
              <button :disabled="!row.process_control_v2||row.players!==0" @click="open('restart')">安全重启</button>
            </template>
            <button @click="open('maintain')">停服维护</button>
            <template v-if="canEnd(row)||stopping===row.id">
              <button id="stopGameNow" class="danger" :disabled="!!stopping||busy||sending" @click="stopGame(row)">{{stopping===row.id?'正在停止…':'一键停服'}}</button>
              <small>立即结束本服游戏进程，在线玩家会断开，未保存的进度可能丢失。守护程序继续运行。</small>
            </template>
            <button v-else-if="row.process_status!=='stopped'||row.desired_process==='running'" class="danger" @click="open('stop')">请求停止游戏</button>
            <small>{{row.process_control_v2?'安全重启需最新名单确认空服。':'升级守护程序后可暂停自动重启和安全重启。'}}</small>
          </div>
          <template v-if="(owner||data.platform)&&!row.center_locked&&row.game_kind==='classified'">
            <template v-if="row.process_owner==='managed'&&!row.mcsm&&row.host_boot">
              <h3>开机恢复</h3>
              <p>{{row.node_service?'Windows 服务运行中':'当前为手动启动，请先注册 Windows 服务才能随系统启动'}} · {{row.node_elevated?'管理员权限':'普通权限'}}</p>
              <div class="fline"><strong>{{row.boot_resume?'恢复上次运行状态':'开机后保持停止'}}</strong>
                <button @click="open(row.boot_resume?'bootOff':'bootOn')">{{row.boot_resume?'关闭':'开启'}}开机恢复</button>
              </div>
              <small>手动停服、维护、故障挂起或暂停自动重启时保持停止。</small>
            </template>
          </template>
          </section>
          <section v-if="(area==='files'||area==='process')&&(data.platform||owner)">
            <h3 v-if="area==='files'">文件管理</h3>
            <InstanceDesk v-if="row.game_kind==='classified'&&!row.center_locked&&(row.mcsm||row.deploy_mode==='mcsm'||row.process_owner==='managed'&&row.host_boot)"
              :key="[row.id,area,row.mcsm].join('-')" :actor="data.actor" :server="row.id" :panel="row.mcsm" :saved="row.panel_saved"
              :view="area" :direct="row.deploy_mode==='mcsm'" :system="data.platform&&!row.mcsm" :locked="row.maintenance||row.center_locked" @updated="refresh"/>
            <p v-else>此服尚无可用的文件或进程接口，请检查接入方式和锁定状态。</p>
          </section>
          <section v-if="owner" v-show="area==='install'">
            <h3>插件与守护程序</h3>
            <p v-if="row.game_kind==='classified'">下次部署　<strong>{{deploymentNames[row.deploy_mode||'']||'未设置'}}</strong>　{{row.deploy_port?'游戏 UDP 端口 '+row.deploy_port:''}}　·　最近上报的启停归属　{{row.process_owner==='managed'?'节点守护':row.process_owner==='platform'?'外部面板':'尚未上报'}}</p>
            <div class="fline">
              <template v-if="!row.center_locked&&row.game_kind==='classified'">
                <button id="changeDeployment" @click="open('deploy')">更改部署方式</button>
                <button class="primary" id="installerFleet" @click="open('setup')">下载一键安装器</button>
              </template>
              <button v-if="!row.center_locked" id="installFleet" @click="open('install')">下载完整压缩包</button>
              <button @click="open('files')">仅下载更新文件</button>
              <button @click="open('rename')">修改服名</button>
              <a :href="'/workspace.html?login=owner&page=servers&server='+row.id">连接详情与配置</a>
              <a v-if="!row.center_locked&&!row.update_only" :href="'/workspace.html?login=owner&page=servers&focus=credential&server='+row.id">更换接入凭据</a>
            </div>
            <p>保存设置不影响在线游戏。切换时请停服，备份并移出旧站点文件后重新安装。仅更新文件不含配置与启动脚本。</p>
          </section>
        </template>
        </template>
        <section v-if="!row.update_only||bin" v-show="area==='access'||bin">
        <template v-if="row.center_locked||row.appeal||canManage">
          <h3>中心管控</h3>
          <p v-if="row.appeal">{{row.decision?row.decision==='approve'?'复核通过':'复核驳回':'待复核'}} · {{row.description}} {{row.comment}}</p>
          <div class="fline">
            <button v-if="row.appeal&&!row.decision&&canManage&&row.applicant!==data.actor" @click="open('review')">处理复核</button>
            <button v-if="canManage&&(!row.appeal||row.decision)&&(!bin||row.center_locked)" @click="open(row.center_locked?'unlock':'lock')">{{row.center_locked?'解除锁定':'中心锁定'}}</button>
            <button v-if="owner&&row.center_locked&&(!row.appeal||row.decision)&&!bin" @click="open('appeal')">申请复核</button>
            <button v-if="data.platform&&!bin&&row.space" @click="open('rename')">修改服名</button>
            <button v-if="data.platform" @click="open('grant')">分配运维权限</button>
            <button v-for="t in data.teams.filter(t=>t.servers.includes(row!.id))" :key="t.id" @click="editTeam(t)">{{t.name}}组 · {{duties[t.duty]}}</button>
            <button v-for="g in grants" :key="g.account_id" @click="open('grant',g)">{{g.name}} · {{duties[g.duty]}}</button>
          </div>
        </template>
        <h3>数据与接入</h3>
        <p v-if="!bin&&row.refresh_requested&&!row.refresh_confirmed&&row.refresh_attempts>=3&&row.connected" role="alert">节点仍在拉取策略，插件尚未确认。无需重复提交。若节点窗口标题以「选择」开头，请按 Esc 退出选择，再检查游戏是否运行及插件日志。</p>
        <div class="fline" v-if="!bin&&row.issued">
          <button v-if="row.duty!=='observer'&&(!row.center_locked||canManage)" @click="open('sync')">重新同步策略</button>
          <small v-if="row.refresh_requested">{{row.refresh_confirmed?'摘要已确认 · '+time(row.refresh_confirmed):
            row.refresh_attempts?'已下发 '+row.refresh_attempts+' 次，等待插件确认':'待节点拉取 · '+time(row.refresh_requested)}}</small>
        </div>
        <p>{{row.histories}} 条活动记录　 {{row.penalties}} 条处罚　 {{row.cases}} 项待审　 {{row.tasks}} 条待执行指令</p>
        <div class="fline" v-if="!bin&&(canManage||owner&&!row.center_locked)">
          <button v-if="data.platform&&!row.center_locked" @click="open('transfer')">移交空间</button>
          <button id="removeFleet" class="danger" @click="open(row.ever_connected&&!managed(row)?'detach':'remove')"><Trash2/>{{row.ever_connected&&!managed(row)?'仅移除接入':'移入回收站'}}</button>
          <small>保留本机文件和历史记录</small>
        </div>
        </section>
      </div>
    </div>
  </div>
  <dialog ref="dialog" aria-labelledby="fleetTitle" @cancel.prevent="cancelFleet">
    <form @input="draftChanged=true" @submit.prevent="submit">
      <h2 id="fleetTitle">{{titles[mode]}}</h2><b v-if="target&&mode!=='team'">{{target.name}} · {{target.workspace}}</b>
      <template v-if="mode==='team'&&draft">
        <label>组名<input required maxlength="64" v-model="draft.name"></label>
        <label>组内职责<select v-model="draft.duty"><option value="observer">观察员 · 仅查看</option><option value="operator">运维员 · 进程控制</option><option value="supervisor">主管 · 锁定、复核与移除</option></select></label>
        <small>同一账号有多个授权来源时取最高级别。删除一个组不会取消其他授权。</small>
        <div class="fline"><input class="fexpand" v-model="entry" placeholder="姓名或邮箱" aria-label="查找账号" @keydown.enter.prevent="find"><button type="button" @click="find" :disabled="busy">查找账号</button></div>
        <div class="fscroll" v-if="accounts.length"><button v-for="a in accounts" :key="a.id" type="button" @click="addMember(a)" :disabled="draft.members.includes(a.id)">＋ {{a.name}} {{a.email}}</button></div>
        <div class="fline">已选 {{draft.members.length}} 人<button type="button" v-for="(m,i) in draft.members" :key="m" @click="draft.members.splice(i,1);draft.names.splice(i,1)">{{draft.names[i]}} · {{m.slice(0,6)}} ×</button></div>
        <input v-model="teamQuery" aria-label="按服名筛选" placeholder="筛选逻辑服">
        <div class="fscroll"><label v-for="s in rows.filter(s=>(!s.retired_at||draft!.servers.includes(s.id))&&s.name.includes(teamQuery))" :key="s.id">
          <input type="checkbox" v-model="draft.servers" :value="s.id"> {{s.workspace}} / {{s.name}} {{s.retired_at?'（已移除，保存前请取消勾选）':''}}</label></div>
        <small>已选 {{draft.servers.length}} 台逻辑服</small>
        <button type="button" v-if="draft.version" :disabled="busy" class="danger" @click="saveTeam(true)">删除运维组</button>
      </template>
      <template v-else-if="mode==='create'||mode==='rename'">
        <label v-if="data?.platform&&mode==='create'">所属空间<select v-model="destination" required><option value="">请选择服主空间</option><option v-for="w in data.spaces" :value="w.id" :key="w.id">{{w.name}} · {{w.owner}} · {{w.id.slice(0,8)}}</option></select></label>
        <label>逻辑服名称<input id="fleetInput" v-model="entry" required maxlength="80" autofocus></label>
        <label v-if="mode==='create'">游戏类型<select v-model="game"><option value="classified">Classified Site</option><option value="scpsl">SCP SL · LabAPI</option></select></label>
      </template>
      <template v-else-if="mode==='transfer'">
        <label>新服主空间<select required v-model="destination"><option value="">选择目标空间</option><option v-for="w in data?.spaces.filter(w=>w.id!==target?.space)" :key="w.id" :value="w.id">{{w.name}} · {{w.owner}} · {{w.id.slice(0,8)}}</option></select></label>
        <p>原编号停止接入并只保留历史，不可恢复。新空间获得同名、全新编号的维护中逻辑服。权限、凭据、处罚和配置不会转交。需重新部署。</p>
      </template>
      <template v-else-if="['install','deploy','setup'].includes(mode)">
        <template v-if="target?.game_kind==='classified'">
        <label>游戏服 UDP 端口<input v-model.number="port" type="number" min="1" max="65535" required placeholder="填写 config.ini 中 port 的值" aria-describedby="gamePortHint"></label>
        <small id="gamePortHint">打开游戏根目录的 <b>config.ini</b>，找到 <b>port</b>。例如看到 <b>port: 5341</b>，这里就填 <b>5341</b>。这里只登记游戏端口，不会修改游戏配置。守护程序主动连接中心，无需另填端口。</small>
        <label>部署方式<select id="fleetDeploymentMode" v-model="hosting"><option value="managed">独立服务器 · 守护程序启停游戏</option><option value="platform">云面板启动游戏 · 独立节点同步</option><option value="mcsm">固定启动 · 仅插件直连</option></select></label>
        <small>{{hosting==='mcsm'?'只安装插件和连接配置，不含守护程序和启动脚本。保留原启动项。':hosting==='managed'?'安装器自动注册开机服务，优先使用本地系统账户，失败时改用本服专用账户。游戏是否随开机恢复可在「运行与守护」中设置。':'双击「启动节点.cmd」保持同步，游戏仍由云面板启动。'}}</small></template>
        <p v-if="mode==='deploy'">保存后下次下载沿用此选择。当前游戏不会停止，原凭据继续有效。</p>
        <p v-else-if="mode==='setup'">请先停服并备份旧部署。30 分钟内将安装器放到游戏根目录，以管理员身份运行后自动安装。中心签发新包时旧凭据立即失效。成功后安装器移入回收站，请勿转发。</p>
        <p v-else>完整压缩包解压到游戏根目录。签发新凭据会让原凭据立即失效。已有节点更新请选「仅下载更新文件」。</p>
      </template>
      <template v-else-if="mode==='grant'">
        <div class="fline"><input class="fexpand" aria-label="姓名或邮箱" placeholder="姓名或邮箱" v-model="entry" @keydown.enter.prevent="find"><button type="button" @click="find" :disabled="busy">查找</button></div>
        <select v-model="account" required aria-label="管理账号"><option value="">请选择账号</option><option v-for="a in accounts" :key="a.id" :value="a.id">{{a.name}} {{a.email}}</option></select>
        <select v-model="level" aria-label="权限范围"><option value="observer">观察员 · 仅查看</option><option value="operator">运维员 · 进程控制</option><option value="supervisor">主管 · 锁定、复核与移除</option><option value="remove">收回权限</option></select>
        <p>仅对这台逻辑服生效。请让对方用被授权邮箱从「中心管理与运维」登录，在工作台点「我的运维授权」进入服务器控制。</p>
        <p><a href="/workspace.html?login=platform" target="_blank" rel="noopener">打开中心登录页</a> · <button type="button" @click="copyOpsLink">复制登录链接</button></p>
      </template>
      <template v-else-if="mode==='review'||mode==='appeal'">
        <p v-if="mode==='review'">{{target?.description}}</p>
        <select v-if="mode==='review'" v-model="decision" aria-label="复核决定"><option value="reject">维持锁定</option><option value="approve">解除锁定</option></select>
        <label>{{mode==='review'?'复核意见':'复核说明'}}<textarea required maxlength="800" v-model="entry"></textarea></label>
      </template>
      <template v-else-if="mode==='remove'||mode==='detach'">
        <p>撤销凭据与组关联，取消 {{target?.tasks}} 条待执行指令。保留历史与审计。服主本人移除后 30 天内可自行恢复。</p>
        <label v-if="mode==='detach'"><input type="checkbox" v-model="confirmed" required>我已了解本机游戏可能仍在运行，需自行确认停服。</label>
      </template>
      <p v-else-if="mode==='sync'">下一次节点连接时重新拉取中心策略。离线期间保持等待，不会重启游戏。</p>
      <p v-else-if="mode==='handover'">请先停用其他面板的自动拉起。节点会等待原游戏退出，随后按本机配置启动并守护游戏。若原进程已经退出，可能立即启动。无需重装或重新签发凭据。</p>
      <p v-else-if="mode==='stop'&&target?.process_status==='untracked_process'">取消守护启动计划，当前未接管的游戏会继续运行。若已开始接管，停止指令会让受管游戏停服。</p>
      <p v-else-if="mode==='bootOn'||mode==='bootOff'">只影响下次 Windows 开机。需要安装 Windows 服务，节点连接中心后执行。已手动停止的游戏保持停止。</p>
      <p v-else-if="mode==='pause'">当前游戏继续运行。进程退出后，守护程序将暂停自动拉起。</p>
      <p v-else-if="mode==='restore'">恢复原编号，保持维护状态。旧凭据不再有效。</p>
      <p v-else-if="mode==='lock'">锁定后向受管节点请求停服，服主、成员和普通运维人员将无法查看或管理此服。失联或由云面板托管时需另行确认本机状态。</p>
      <p v-else-if="mode==='end'||mode==='unlock'">解除限制后游戏保持停止，需另行启动。</p>
      <p v-else-if="mode==='files'">仅下载程序文件，保留现有接入凭据。</p>
      <p v-else>当前在线人数 {{target?.players??'未知'}}，操作仅影响所选逻辑服。{{risky?'停服会中断当前对局。':''}}</p>
      <p role="alert" v-if="issue">{{issue}}</p>
      <div class="fline"><button type="button" :disabled="busy" @click="cancelFleet">取消</button><button id="confirmFleet" :class="risky?'red':'primary'" :disabled="busy">{{busy?'正在提交…':'确认'+titles[mode]}}</button></div>
    </form>
  </dialog>
</div>
</template>
