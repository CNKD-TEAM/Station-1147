// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
// Only closed sets, normalized releases and timestamps can enter exported diagnostics.
type Input = {
  deploy_mode:string|null; mcsm:boolean; process_owner:string; process_status:string
  plugin_version?:string|null; node_version?:string|null; plugin_target?:string|null
  node_target?:string|null; plugin_job?:string|null; node_job?:string|null
  plugin_seen?:string|null; process_reported_at?:string|null; last_poll?:string|null
  plugin_verified?:string|null; panel_phase?:string|null; panel_busy?:boolean
  recent:boolean; connected:boolean; plugin_online:boolean; plugin_stop_pinned?:boolean
  round_state?:string|null; players:number|null; desired_process:string; restart_paused:boolean
  center_locked:boolean; maintenance:boolean; restart_pending:boolean
}
const version=(s?:string|null)=>s&&/^\d{1,9}(?:\.\d{1,9}){2,3}$/.test(s)?s:'未知'
const stamp=(s?:string|null)=>s&&Number.isFinite(Date.parse(s))?new Date(s).toISOString():'未收到'
const state=(s:string|undefined|null,labels:Record<string,string>)=>s&&Object.hasOwn(labels,s)?labels[s]:'未确认'
function step(row:Input) {
  if(row.panel_busy)return '面板正在执行，请等待面板回执'
  if(row.panel_phase==='restored')return '面板已回退，请核对启动日志'
  if(['attention','failed'].includes(row.panel_phase||''))return '请核对面板连接、实例和文件权限'
  if(row.plugin_verified&&row.plugin_target)return '已确认目标版本'
  return state(row.plugin_job,{
    waiting_stop:row.process_status==='stopped'&&row.recent?'已确认停止，等待替换回执':
      row.process_status==='stopping'&&row.recent?'已请求停止，等待进程退出':'已验签，等待确认停止',
    queued:'等待节点验签',installed:'已替换，待启动验证',invalid_signature:'验签失败，请核对发布证书',
    error:'替换失败，请核对文件权限',auto_rolled_back:'已回退，请核对启动日志',
    no_backup:'缺少回退包',paused:'已暂停',cancelled:'已取消'
  })
}
export function updatePlan(row:Input,plugin?:string|null,node?:string|null) {
  const managed=row.process_owner==='managed'&&!row.mcsm
  const direct=!managed&&row.deploy_mode==='mcsm'
  const known=row.plugin_online&&Number.isInteger(row.players)&&row.players!==null&&row.players>=0
  const stopped=managed&&row.recent&&row.connected&&row.process_status==='stopped'&&row.desired_process==='stopped'
  const replaced=managed&&row.plugin_job==='waiting_stop'&&row.plugin_stop_pinned===false&&row.process_status==='running'&&!row.plugin_verified
  const advice=()=>{
    if(row.center_locked||row.maintenance)return '中心锁定或维护中，请联系负责人核对。'
    if(row.restart_pending||row.panel_busy)return '已有操作在执行，请等待回执。'
    if(replaced)return '进程已更换，先核实归属和最新名单，再重新确认。'
    if(!managed&&!row.mcsm)return direct?'未绑定 MCSManager。请下载签名包，在面板停服后手动替换。':'先在外部面板确认停服，再让独立节点同步。'
    if(managed&&(!row.connected||!row.recent))return '守护或进程回报过期。请先检查节点连接。'
    if(known&&row.players!==0)return '仍有玩家在线，等待玩家离开并刷新名单。'
    if(stopped)return '游戏已停止，更新后保持停止，下次启动再核对版本。'
    if(!known)return row.mcsm?'名单未知。仅在面板确认停服时可更新，更新后保持停止。':'名单未知，请先刷新确认空服。'
    if(managed&&row.restart_paused)return '自动重启已暂停。请先核对运行计划。'
    if(row.round_state!=='waiting')return '请等待回合结束，重新核对空服状态。'
    if(managed&&(row.desired_process!=='running'||row.process_status!=='running'))return '进程状态正在变化，请等待稳定后重新核对。'
    return row.mcsm?'面板需确认实例状态和文件权限。原先运行时，更新后恢复运行。':'守护会再次核对进程和空服状态，更新后验证新版本。'
  }
  return {
    '接入方式':managed?'独立服务器守护':row.mcsm?'已绑定 MCSManager':direct?'仅插件直连':'云面板与独立节点',
    '游戏进程':!managed?'由外部面板控制':!row.recent?'回报过期':state(row.process_status,{running:'运行中',stopped:'已停止',starting:'启动中',stopping:'停止中',untracked_process:'归属待核对',stop_requires_operator:'需本机停服',restart_limit:'重启已挂起',supervisor_error:'守护异常'}),
    '最新名单':known?row.players+' 人':'未知',
    '插件版本':version(row.plugin_version)+' → '+version(row.plugin_target&&!row.plugin_verified?row.plugin_target:plugin),
    '插件任务':step(row),
    ...(!direct&&!row.mcsm?{
      '守护版本':version(row.node_version)+' → '+version(row.node_target&&['queued','installing'].includes(row.node_job||'')?row.node_target:node),
      '守护任务':state(row.node_job,{queued:'已下发',installing:'等待新版本连接',verified:'已验版',completed:'已完成',failed:'升级失败',rollback:'已回退',timeout:'等待超时',cancelled:'已取消'}),
      '节点心跳 UTC':stamp(row.last_poll),'进程回报 UTC':stamp(row.process_reported_at)
    }:{}),
    '插件心跳 UTC':stamp(row.plugin_seen),
    '更新前核对':advice()
  }
}
