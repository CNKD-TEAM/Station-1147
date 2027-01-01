// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
import assert from 'node:assert/strict'
import {updatePlan} from '../src/Station.Web/updatePlan.ts'
const base={process_owner:'managed',process_status:'running',desired_process:'running',round_state:'waiting',
  connected:true,plugin_online:true,recent:true,players:0,plugin_version:'0.9.17',node_version:'5.18.7',
  name:'private',id:'private',panel_stamp:'private',panel_detail:'private',plugin_seen:'2027-01-01T12:00:00Z'}
const plan=changes=>updatePlan({...base,...changes},'0.9.19','5.18.8')
assert.match(plan({}).更新前核对,/核对进程/)
assert.match(plan({players:1}).更新前核对,/在线/)
assert.equal(plan({players:null}).最新名单,'未知')
assert.equal(plan({plugin_online:false}).最新名单,'未知')
assert.match(plan({process_status:'stopped',desired_process:'stopped'}).更新前核对,/保持停止/)
assert.match(plan({process_status:'stopping',plugin_job:'waiting_stop'}).插件任务,/等待进程退出/)
assert.match(plan({plugin_job:'waiting_stop',plugin_stop_pinned:false}).更新前核对,/进程已更换/)
assert.match(plan({plugin_job:'installed'}).插件任务,/待启动验证/)
assert.match(plan({connected:false}).更新前核对,/过期/)
assert.match(plan({process_owner:'platform',deploy_mode:'platform'}).更新前核对,/外部面板/)
assert.match(plan({process_owner:'platform',deploy_mode:'mcsm'}).更新前核对,/未绑定/)
assert.match(plan({mcsm:true,players:null}).更新前核对,/面板确认停服/)
assert.match(plan({mcsm:true,panel_phase:'failed'}).插件任务,/权限/)
assert.ok(!JSON.stringify(plan({plugin_version:'private',node_job:'private',process_status:'private',last_poll:'private'})).includes('private'))
console.log('PASS: 3 hosting modes, stale roster, empty, occupied, replaced process, offline, panel failure, stop, restart and diagnostic fields')
