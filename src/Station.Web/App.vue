<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: FSL-1.1-MIT -->
<script setup lang="ts">
import { computed, ref, onMounted, onUnmounted, nextTick } from 'vue'
import {
  Activity, ArrowLeft, ArrowUpRight, BookOpen, ChevronLeft, ChevronRight, CircleAlert,
  ClipboardList, LayoutDashboard, Menu, RefreshCw, Search, ServerCog, Settings,
  ShieldCheck, UsersRound, X, Shield, LogOut, Radio, Network
} from 'lucide-vue-next'
import { api, ApiError, type Action, type Row, type Snapshot, type Server } from './api'
import ActionDialog from './ActionDialog.vue'
import Profile from './Profile.vue'
import Directory from './Directory.vue'
import PlayerIdentity from './PlayerIdentity.vue'
import './profile.css'

const data=ref<Snapshot>()
const loading=ref(false), auto=ref(true), menu=ref(false)
const now=ref(Date.now()), last=ref(0), sent=ref(0)
const error=ref(''), notice=ref(''), denied=ref(false)
const server=ref(''), search=ref(''), team=ref(''), status=ref(''), page=ref(1)
const target=ref<{row:Row,action:Action}>()
const route=ref(location.hash)
const directory=computed(()=>route.value==='#/players')
const directoryVisited=ref(false)
const profile=computed(()=>route.value.match(/^#\/player\/([0-9a-f-]{36})\/(\d+)(\?from=directory)?$/))
const revision=ref(0)
const permissionKey=computed(()=>[data.value?.actor,data.value?.scope,...servers.value.map(s=>s.id).sort()].join('/'))
const can=(p:string)=>data.value?.permissions.includes(p)
const work=(page:string)=>page==='siteAudit'?'/v2/audit.html':page==='servers'&&data.value?.role==='owner'?'/v2/fleet.html':'/workspace.html?login='+data.value?.role+'&page='+page
const nav=computed(()=>[
  {page:'home',name:'工作台',icon:LayoutDashboard},
  {page:'live',name:'实时玩家',icon:Activity},
  {page:'playerHistory',name:'玩家目录',icon:BookOpen,hide:!can('penalty.read')},
  {page:'servers',name:'服务器节点',icon:ServerCog},
  {page:'tools',name:'警告与处罚',icon:Shield,hide:!can('penalty.read')&&!can('warning.read')},
  {page:'team',name:'成员与权限',icon:UsersRound,hide:data.value?.role!=='owner'},
  {page:'siteAudit',name:'审计日志',icon:ClipboardList,hide:!can('audit.read')},
  {page:'sessions',name:'账号安全',icon:Settings}
].filter(i=>!i.hide))
const servers=computed(()=>data.value?.servers||[])
const selected=computed(()=>servers.value.filter(s=>!server.value||s.id===server.value))
function fresh(s:Server){return !!s.seen && s.ttl>0 && now.value<sent.value+s.ttl}
const valid=computed(()=>selected.value.filter(fresh))
const stale=computed(()=>selected.value.filter(s=>!fresh(s)))
const all=computed(()=>valid.value.flatMap(s=>s.players.map(p=>({...p,server:s}))))
const online=computed(()=>servers.value.filter(fresh).flatMap(s=>s.players.map(p=>({...p,server:s}))))
const teams=computed(()=>Array.from(new Set(all.value.map(p=>p.team).filter((s):s is string=>!!s))))
const order=ref('server')
const compare=new Intl.Collator('zh-CN',{numeric:true,sensitivity:'base'})
const normalize=(text?:string|null)=>(text||'').normalize('NFKC').trim().toLowerCase()
const namesakes=computed(()=>{
  const first=new Map<string,string>(),duplicates=new Set<string>()
  for(const p of all.value){
    const name=normalize(p.nickname)
    if(!name)continue
    if(first.has(name)&&first.get(name)!==p.uid)duplicates.add(name)
    else first.set(name,p.uid)
  }
  return duplicates
})
const filtered=computed(()=>{
  const term=normalize(search.value)
  const uid=term.match(/^uid\s*[:#]?\s*(\d+)$/)?.[1]
  const words=term.split(/\s+/).filter(Boolean)
  const results=all.value.filter(p=>{
    if(team.value&&team.value!==p.team)return false
    if(status.value&&status.value!==(p.ambiguous?'multiple':p.isProtected?'protected':'regular'))return false
    if(uid)return p.uid===uid
    if(/^\d+$/.test(term))return p.uid===term||normalize(p.nickname)===term
    if(!term)return true
    const fields=[p.nickname,p.team,p.role,p.location,p.server.name].map(normalize)
    return words.every(word=>p.uid===word||fields.some(f=>f.includes(word)))
  })
  const by=(p:Row)=>order.value==='uid'?p.uid:order.value==='name'?p.nickname:order.value==='team'?p.team||'未分配':p.server.name
  return results.sort((a,b)=>Number(b.uid===term)-Number(a.uid===term)||compare.compare(by(a),by(b))||
    compare.compare(a.uid,b.uid)||compare.compare(a.server.id,b.server.id)||compare.compare(a.session,b.session))
})
const size=20
const pages=computed(()=>Math.max(1,Math.ceil(filtered.value.length/size)))
const current=computed(()=>Math.min(page.value,pages.value))
const visible=computed(()=>filtered.value.slice((current.value-1)*size,current.value*size))
function waitingForRole(p:Row) {
  return !p.ambiguous && !p.team && !p.role && p.server.round==='waiting'
}
const storageKey=()=> 'cnkd:live:'+data.value?.scope+':'+data.value?.role
function reset(){search.value='';team.value='';status.value='';page.value=1}
function choose(){team.value='';page.value=1;sessionStorage.setItem(storageKey(),server.value)}
function clearLive(){reset();order.value='server';server.value='';choose()}
function lock(p:Row){
  if (error.value) return '等待重新连接中心'
  if (!p.server.connected) return '节点已断开'
  if (p.ambiguous) return '同服存在多个会话'
  if (p.isProtected&&!can('member.override')) return '原生管理员保护'
  return ''
}
const unavailable=computed(()=>{
  if (!target.value) return ''
  const row=target.value.row
  const actual=online.value.find(p=>p.server.id===row.server.id && p.server.boot===row.server.boot &&
    p.uid===row.uid && p.session===row.session)
  return actual?lock(actual):'原会话已失效。已保留输入，请重新选择玩家。'
})
function done(message:string){notice.value=message;target.value=undefined;revision.value++;refresh()}
async function refresh(){
  if(loading.value) return
  loading.value=true
  const start=Date.now()
  try {
    const next=await api<Snapshot>('/workspace/admin/v2/live')
    if(data.value && (data.value.actor!==next.actor||data.value.scope!==next.scope||data.value.role!==next.role||
        data.value.permissions.slice().sort().join()!==next.permissions.slice().sort().join())){
      reset();notice.value='当前权限或登录身份已变更，名单已重新加载。'
      target.value=undefined;server.value='';route.value='#/live'
      history.replaceState(null,'',route.value)
    }
    const first=!data.value
    data.value=next
    if(first) server.value=sessionStorage.getItem(storageKey())||''
    if(server.value&&!next.servers.some(s=>s.id===server.value)){
      server.value='';reset();notice.value='原逻辑服已不在授权范围，当前显示全部授权服。'
    }
    sent.value=start;now.value=last.value=Date.now();error.value='';denied.value=false
  }catch(e){
    const problem=e as ApiError
    error.value=problem.message
    if(problem.status===401||problem.status===403){
      data.value=undefined;target.value=undefined;denied.value=true;notice.value='';reset()
    }
  }finally{loading.value=false}
}
async function logout(){
  try{await api('/workspace/logout',{});location.replace('/workspace.html')}
  catch(e){error.value=(e as Error).message}
}
let scroll=0, focus:HTMLElement|null=null
function remember(){scroll=window.scrollY;focus=document.activeElement as HTMLElement}
async function changeRoute(){
  const returning=!!profile.value
  if(directory.value)directoryVisited.value=true
  route.value=location.hash;menu.value=false;notice.value=''
  if(!profile.value) target.value=undefined
  await nextTick()
  if(profile.value||!returning) window.scrollTo(0,0)
  else {window.scrollTo(0,scroll);focus?.focus({preventScroll:true})}
}
function resume(){now.value=Date.now();if(!document.hidden && (auto.value||denied.value))refresh()}
let timer:number
onMounted(()=>{
  refresh()
  timer=window.setInterval(()=>{
    now.value=Date.now()
    if(auto.value && !document.hidden && !denied.value && now.value-lastTry>=2000){
      lastTry=now.value;refresh()
    }
  },250)
  window.addEventListener('hashchange',changeRoute)
  document.addEventListener('visibilitychange',resume)
})
let lastTry=Date.now()
onUnmounted(()=>{
  clearInterval(timer);window.removeEventListener('hashchange',changeRoute)
  document.removeEventListener('visibilitychange',resume)
})
</script>

<template>
  <section v-if="!data" class="card welcome">
    <b class="brand"><Network/> CNKD</b><h1>实时玩家</h1>
    <p role="status">{{error||'正在读取授权游戏服…'}}</p>
    <div class="row" v-if="error">
      <a class="primary btn" href="/workspace.html" target="_blank" rel="noopener">打开工作台登录 <ArrowUpRight/></a>
      <button @click="refresh">重新连接</button>
    </div>
  </section>
  <template v-else>
    <button v-if="menu" aria-label="关闭侧栏" class="mask" @click="menu=false"></button>
    <aside :class="{open:menu}" @keydown.esc="menu=false">
      <div class="brand"><Network/> CNKD <span>管理中心</span></div>
      <p class="space">{{data.workspace}}</p>
      <nav>
        <a v-for="i in nav" :key="i.page" :href="i.page==='live'?'#/live':i.page==='playerHistory'?'#/players':work(i.page)"
           :aria-current="i.page===(profile||directory?'playerHistory':'live')?'page':undefined"
           @click="menu=false"><component :is="i.icon"/>{{i.name}}</a>
      </nav>
      <footer>
        <div class="row"><span class="avatar">{{data.name.slice(0,1)}}</span>
          <span class="truncate">{{data.name}}<small>{{data.role==='owner'?'服主':'管理成员'}}</small></span>
          <button class="plain" aria-label="退出登录" title="退出登录" @click="logout"><LogOut/></button>
        </div>
      </footer>
    </aside>
    <main>
      <header>
        <button class="toggle plain" aria-label="展开导航" @click="menu=true"><Menu/></button>
        <h1 v-if="!profile&&can('penalty.read')" class="player-views" aria-label="玩家列表切换">
          <a href="#/live" :aria-current="!directory?'page':undefined">实时玩家</a>
          <a href="#/players" :aria-current="directory?'page':undefined">玩家目录</a>
        </h1>
        <h1 v-else>{{profile?'玩家档案':directory?'玩家目录':'实时玩家'}}</h1>
        <div class="sync"><span :class="['dot',{off:error||!auto}]"></span>
          {{error?'连接中断':!auto?'已暂停刷新':'名单更新于 '+new Date(last).toLocaleTimeString('zh-CN',{hour12:false})}}
        </div>
        <label class="check"><input type="checkbox" v-model="auto" @change="auto&&refresh()">自动刷新</label>
        <button @click="revision++;refresh()" :disabled="loading" aria-label="刷新页面"><RefreshCw/><span class="wide">刷新</span></button>
      </header>
      <div class="wrap">
        <div class="alert" v-if="error" role="alert"><CircleAlert/>{{error}} 即时操作暂不可用。</div>
        <div v-if="notice" class="alert success" role="status">{{notice}}<button class="plain" aria-label="关闭消息" @click="notice=''"><X/></button></div>
        <div v-if="can('penalty.read') && (directoryVisited||directory||profile?.[3])" v-show="directory">
          <Directory :key="permissionKey" :servers="servers" :active="directory" :revision="revision"
            :roster="servers.map(s=>s.id+(fresh(s)?s.players.map(p=>p.session+p.nickname).join(','):'?')).join('/')" @remember="remember"/>
        </div>
        <template v-if="profile">
          <a :href="profile[3]?'#/players':'#/live'" class="back"><ArrowLeft/>返回{{profile[3]?'玩家目录':'实时玩家'}}</a>
          <Profile v-if="can('penalty.read') && (profile[3] || servers.some(s=>s.id===profile![1]))"
            :key="route+permissionKey" :server="profile[1]" :uid="profile[2]" :data="data" :revision="revision"
            :online="online.filter(p=>p.uid===profile![2])" :offline="servers.some(s=>!fresh(s))"
            @act="value=>target=value"/>
          <div v-else class="alert">没有此逻辑服的玩家档案权限。</div>
        </template>
        <div v-else-if="directory&&!can('penalty.read')" class="alert">当前管理组未获处罚查看权限。</div>
        <template v-else-if="!directory">
          <div class="scope">
            <div><small>在线玩家</small><strong>{{valid.length?all.length:'—'}}</strong>
              <span v-if="valid.length">{{stale.length?'仅统计有效名单':'人'}}</span></div>
            <div><small>节点已连接</small><strong>{{selected.filter(s=>s.connected).length}}</strong> / {{selected.length}}</div>
            <div><small>有效名单</small><strong>{{valid.length}}</strong> / {{selected.length}}</div>
            <a :href="work('servers')"><ServerCog/>节点详情<ArrowUpRight/></a>
          </div>
          <div class="alert" v-if="stale.length">
            <CircleAlert/><div v-for="s in stale" :key="s.id">{{s.name}} · {{s.seen?'名单已过期':'暂无插件回报'}}</div>
          </div>
          <section class="card players-live">
            <div class="filters">
              <label class="find"><Search/><input id="query" type="search" v-model="search" @input="page=1"
                 aria-label="搜索昵称、UID、服名、阵营、角色或房间" placeholder="昵称、UID、角色或房间" maxlength="100"></label>
              <select aria-label="逻辑服" v-model="server" @change="choose">
                <option value="">全部授权服</option>
                <option v-for="s in servers" :key="s.id" :value="s.id">{{s.name}} · {{!s.connected?'节点离线':fresh(s)?s.players.length+' 人':'待回报'}}</option>
              </select>
              <select aria-label="阵营" v-model="team" @change="page=1">
                <option value="">全部阵营</option>
                <option v-for="t in new Set([...teams,...(team?[team]:[])])" :key="t">{{t}}</option>
              </select>
              <select aria-label="玩家状态" v-model="status" @change="page=1">
                <option value="">全部状态</option><option value="regular">普通在线</option>
                <option value="protected">管理保护</option><option value="multiple">多会话</option>
              </select>
              <select aria-label="玩家排序" v-model="order" @change="page=1">
                <option value="server">按所在服</option><option value="uid">按 UID</option>
                <option value="name">按昵称</option><option value="team">按阵营</option>
              </select>
              <button class="plain" @click="clearLive">重置</button>
              <small v-if="search||team||status" class="player-results" role="status">匹配 {{filtered.length}} / {{all.length}} 条在线记录</small>
            </div>
            <table v-if="visible.length" aria-label="在线玩家">
              <thead><tr><th>玩家 / UID</th><th>所在服 / 房间</th><th>阵营 / 角色</th><th>状态</th><th>快捷操作</th></tr></thead>
              <tbody id="roster">
                <tr v-for="p in visible" :key="[p.server.id,p.server.boot,p.session,p.uid].join('/')" :data-uid="p.uid">
                  <td><PlayerIdentity :nickname="p.nickname" :uid="p.uid" :duplicate="namesakes.has(normalize(p.nickname))"
                    :href="can('penalty.read')?'#/player/'+p.server.id+'/'+p.uid:undefined" @remember="remember"/></td>
                  <td data-label="所在服">{{p.server.name}}<small>{{p.location || (waitingForRole(p)?'等待开局':p.role==='Spectator'?'观战中':'位置未上报')}}</small></td>
                  <td data-label="阵营 / 角色">
                    <template v-if="waitingForRole(p)">等待分配<small>本局尚未开始</small></template>
                    <template v-else-if="p.ambiguous">多会话<small>无法确认角色</small></template>
                    <template v-else>{{p.team||'阵营未上报'}}<small>{{p.role||'角色未上报'}}</small></template>
                  </td>
                  <td><span v-if="p.ambiguous" class="badge protected">多会话</span>
                    <span v-else-if="p.isProtected" class="badge protected"><ShieldCheck/>{{can('member.override')?'管理员 · 已授权':'管理保护'}}</span>
                    <span v-else class="badge"><Radio/>在线</span></td>
                  <td><div class="actions" role="group" :aria-label="p.nickname+' UID '+p.uid+' 的操作'">
                    <a v-if="can('penalty.read')" @click="remember" :href="'#/player/'+p.server.id+'/'+p.uid">档案</a>
                    <button v-if="can('warning.issue')" :disabled="!!lock(p)" @click="target={row:p,action:'warning'}">警告</button>
                    <button class="danger" v-if="can('live.kick')" :disabled="!!lock(p)" @click="target={row:p,action:'kick'}">踢出</button>
                    <button class="danger" v-if="can('ban.issue')" :disabled="!!lock(p)" @click="target={row:p,action:'ban'}">封禁</button>
                  </div><small v-if="lock(p)&&(p.ambiguous||!p.isProtected||error||!p.server.connected)">{{lock(p)}}</small>
                  <small v-else-if="!can('warning.issue')&&!can('live.kick')&&!can('ban.issue')">当前权限仅可查看</small></td>
                </tr>
              </tbody>
            </table>
            <div class="empty" v-else>
              <UsersRound/>
              <h2>{{!servers.length?'暂无已授权的 Classified Site 逻辑服':!valid.length?'等待有效名单':all.length?'没有匹配的玩家':'当前有效名单中无人在线'}}</h2>
              <button v-if="all.length||server" @click="clearLive">清除筛选</button>
              <a v-else :href="work('servers')">查看服务器节点</a>
            </div>
            <div class="pager">
              <span>{{valid.length?'共 '+filtered.length+' 条':'暂无有效统计'}}</span>
              <button aria-label="上一页" :disabled="current<=1" @click="page=current-1"><ChevronLeft/></button>
              {{current}} / {{pages}}
              <button aria-label="下一页" :disabled="current>=pages" @click="page=current+1"><ChevronRight/></button>
            </div>
          </section>
          <a class="back" :href="work('online')">{{can('live.teleport')||can('live.broadcast')?'传送、广播与指令回执':'查看指令回执'}} <ArrowUpRight/></a>
        </template>
        <ActionDialog v-if="target" v-bind="target" :actor="data.actor" :canSync="can('ban.sync')" :unavailable="unavailable" @close="target=undefined" @done="done"/>
      </div>
    </main>
  </template>
</template>
