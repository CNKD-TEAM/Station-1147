// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import {createServer} from 'node:http'
import {readFile,writeFile} from 'node:fs/promises'
import {spawn} from 'node:child_process'
import {setTimeout as wait} from 'node:timers/promises'
import {join,resolve} from 'node:path'
import {randomUUID} from 'node:crypto'
import assert from 'node:assert/strict'
const [web,edge,scratch]=process.argv.slice(2)
const probe=`
window.addEventListener("load",()=>setTimeout(async()=>{
  try{
    const $=id=>document.getElementById('mt'+id)
    const delay=()=>new Promise(r=>setTimeout(r,160))
    const small=innerWidth<700
    state.view={workspace:{owns:small},servers:[{name:'测试服',id:'local'}]}
    el('console').hidden=false
    el('signIn').hidden=true
    if(innerWidth===390)document.documentElement.dataset.theme='night'
    $(small?'Open':'Settings').click()
    await delay()
    const ok=$('Dialog').open&&$('Admin').hidden===small&&$('Retry').hidden!==small&&$('From').options.length>3
    if(!small){
      $('Key').value='sk-test-browser.test.placeholder'
      $('Save').click()
      await delay()
      if($('Key').value||!$('Notice').textContent.includes('Hello'))throw Error('Save UI')
    }
    $('From').value='ja';$('From').dispatchEvent(new Event('change'))
    $('To').value='fr';$('Text').value='こんにちは';$('Run').click()
    await delay()
    const translated=$('Output').textContent==='Bonjour'
    $('Swap').click()
    const swapped=$('Text').value==='Bonjour'&&$('From').value==='fr'&&$('To').value==='ja'
    if(small){$('Retry').open=true;$('Queue').click();await delay()}
    const mobile=!small||$('Notice').textContent.includes('1 条')
    const fit=$('Dialog').scrollWidth<=$('Dialog').clientWidth+1
    $('Close').click()
    await delay()
    state.view.granted=['penalty.read','ban.revoke']
    state.view.servers[0].game_kind='classified'
    el('titles').hidden=false
    el('home').hidden=true
    const oldApi=api,oldView=state.view
    state.view={...oldView,platform:true,role:'platform',duties:[{id:'local',name:'本服',duty:'supervisor'}]}
    showDuties(state.view)
    if(!el('myDuties').querySelector('a')?.href.endsWith('fleet.html?server=local'))throw Error('ops link')
    api=async path=>{
      const u=new URL(path,location.href),v=u.searchParams.get('view')
      if(v==='spaces')return [{id:'w',team:'t',name:'Test',owner:'Owner',team_name:'组',priority:20}]
      if(v==='servers')return oldView.servers
      if(v==='requests')return []
      if(v==='rank')return [{uid:'456',label:'管理员甲',seconds:3661}]
      if(v==='keys')return [{id:'x',suffix:'123456',created:new Date().toISOString()}]
      if(v==='bans')return {rows:[{player:'456@classified',original:'封禁原因',actor_name:'管理员甲',at:new Date().toISOString()}]}
      return oldApi(path)
    }
    await openStaffDialog('a@example.test')
    if(!el('staffDialog').open||el('staffTeam').options.length!==2)throw Error('invite')
    el('staffDialog').close()
    for(const [id,label] of [['staffRank','1 小时 1 分'],['botKeys','123456'],['bans','封禁原因']]){
      state.active=id
      el(id).hidden=false
      await loadCommunity(id)
      if(!el(id).textContent.includes(label))throw Error(id)
      if(small && (id==='bans'||id==='staffRank')){
        const row=el(id==='bans'?'banRows':'rankRows').querySelector('tbody tr')
        const style=getComputedStyle(row)
        if(parseFloat(style.paddingLeft)<12||style.paddingLeft!==style.paddingRight||row.scrollWidth>row.clientWidth+1)
          throw Error(id+' mobile card insets')
      }
      el(id).hidden=true
    }
    const branches=[{id:'first',name:'示例分服 1 服',game_kind:'classified'},{id:'second',name:'示例分服 2 服',game_kind:'classified'}]
    api=async (path,body)=>body?{stamp:'ok',preview:branches.map(s=>({...s,added:1,inherited:['1147'],skipped:['42']}))}:{groups:[],servers:branches}
    el('titles').hidden=true
    el('branches').hidden=false
    state.active='branches'
    await loadBranches()
    el('branchName').value='示例分服'
    el('branchMembers').querySelector('input').click()
    el('branchFeatures').querySelector('[value=native]').click()
    el('branchFeatures').querySelector('[value=native_bans]').click()
    if(!checked('branchFeatures').includes('bans'))throw Error('native bans require branch bans')
    if(!checked('branchFeatures').includes('admins')||el('branchForm').scrollWidth>el('branchForm').clientWidth+2)throw Error('branch form')
    el('branchForm').requestSubmit()
    await delay()
    if(el('branchReview').hidden||!el('branchDiff').textContent.includes('1147'))throw Error('branch preview')
    el('branchFeatures').querySelector('[value=bans]').click()
    if(checked('branchFeatures').includes('native_bans'))throw Error('native bans still active')
    if(!el('branchReview').hidden)throw Error('stale preview')
    el('branches').hidden=true
    el('titles').hidden=false
    state.view={...state.view,servers:branches}
    state.view={...state.view,role:'owner',platform:false,workspace:{owns:true},servers:branches}
    const paired=branches.map((s,i)=>({...s,branch_id:'group',identities:0,native_seen:i?new Date().toISOString():null,native_count:i?1:0}))
    api=async path=>{
      if(path.endsWith('/branches'))return {servers:paired,groups:[{id:'group',enabled:true,features:['hours','titles','native'],leader:'first',name:'示例分服'}]}
      throw Error('scope test '+path)
    }
    state.active='staffRank'
    await showRankScope('second',communityRun)
    if(!el('rankScope').textContent.includes('分服合并榜')||!el('rankScope').textContent.includes('示例分服 1 服'))throw Error('merged rank')
    state.active='titleList'
    StationPortal.draw(el('nav'),state.view,openScreen)
    if(!canOpen('titleList'))throw Error('title list navigation')
    options('titleListServer',branches.map(x=>[x.id,x.name]))
    options('headServer',branches.map(x=>[x.id,x.name]))
    const titleFixture={members:[{uid:'789',nickname:'伙伴',custom_title:[{text:'值守',color:'#33FFFF'}],effective_title:[{text:'值守',color:'#33FFFF'}]}],groups:[],inherited:[{uid:'888',source:'主服',effective_title:[{text:'继承测试',color:'#FF0000'}]}]}
    const titleApi=api
    let sent
    const nativeRow={uid:'123',number:1,nickname:'猫猫',original_title:[{text:'值班',color:'#33FFFF'}],check:'version'}
    nativeRow.effective_title=nativeRow.original_title
    api=async (path,body)=>{
      if(!path.endsWith('/identity'))return titleApi(path)
      if(body){
        sent=body
        nativeRow.changed=body.action!=='title.restore'
        nativeRow.effective_title=body.action==='title.remove'?[]:body.title||nativeRow.original_title
        return {}
      }
      return {...titleFixture,nativeTitles:path.includes('/second/')?[nativeRow]:[]}
    }
    showScreen('titleList')
    el('titleListServer').value='first'
    await loadTitleList()
    if(!el('titleScope').textContent.includes('主服目前没有可下发的身份'))throw Error('empty source')
    el('titleListServer').value='second'
    await loadTitleList()
    if(!el('titleRows').textContent.includes('值班')||el('titleRows').textContent.includes('456')||!el('titleRows').textContent.includes('猫猫（UID 123）')||!el('titleRows').textContent.includes('UID 888'))throw Error('native title preview')
    const titleRows=el('titleRows')
    if(titleRows.querySelectorAll('tbody tr').length!==3||el('titleList').scrollWidth>el('titleList').clientWidth+2)throw Error('standalone title list')
    el('titleFilter').value='猫猫'
    showTitleRows()
    titleRows.querySelector('button').click()
    if(!el('quickTitle').open||value('quickText')!=='值班'||el('quickTitle').scrollWidth>el('quickTitle').clientWidth+1)throw Error('quick edit')
    el('quickText').value='测试'
    el('quickText').dispatchEvent(new Event('input'))
    el('quickGradient').click()
    el('quickSubmit').click()
    await delay()
    if(sent?.action!=='title.set'||sent.uid!=='123'||sent.check!=='version'||!titleRows.textContent.includes('测试'))throw Error('quick payload')
    titleRows.querySelectorAll('button')[1].click()
    el('quickCancel').click()
    await delay()
    if(sent.action!=='title.set')throw Error('cancel')
    titleRows.querySelectorAll('button')[1].click()
    el('quickSubmit').click()
    await delay()
    if(sent.action!=='title.remove'||titleRows.querySelector('button'))throw Error('remove')
    el('titleRemoved').click()
    titleRows.querySelector('button').click()
    el('quickSubmit').click()
    await delay()
    if(sent.action!=='title.restore')throw Error('restore')
    el('titleRemoved').click()
    titleFixture.groups=[{id:'g7',name:'值班组',number:7,title:nativeRow.original_title,revision:1,rights:[]}]
    for(let n=1;n<=22;n++)titleFixture.members.push({uid:String(1000+n),nickname:n===1?'测试玩家特别长的昵称用来确保手机可以换行':'巡查员 '+n,group_id:'g7',group_name:'值班组',group_title:nativeRow.original_title,effective_title:n===22?[]:nativeRow.original_title,hide_group_title:n===22})
    clearTitleFilters();await loadTitleList()
    if(el('titlePlayers').textContent!=='玩家称号 24'||el('titleRemoved').textContent!=='可恢复 1'||titleRows.querySelectorAll('tbody tr').length!==20)throw Error('title tab counts')
    el('titleGroups').click()
    if(!titleRows.textContent.includes('22 名成员')||!titleRows.textContent.includes('21 人跟随'))throw Error('group counts')
    titleRows.querySelector('[aria-label^=查看成员]').click()
    if(value('titleGroupFilter')!=='g7'||el('titlePager').hidden||el('titleList').scrollWidth>el('titleList').clientWidth+2)throw Error('group filter')
    el('titleNext').click()
    if(titleRows.querySelectorAll('tbody tr').length!==2||!titleRows.textContent.includes('已隐藏')||!el('titleNext').disabled)throw Error('title paging')
    titleFixture.members.splice(1);titleFixture.groups=[];clearTitleFilters();await loadTitleList()
    el('titleOrigin').value='inherited'
    showTitleRows()
    if(!titleRows.textContent.includes('继承测试')||titleRows.textContent.includes('值班'))throw Error('source filter')
    el('titleOrigin').value=''
    el('titleFilter').value='伙伴'
    showTitleRows()
    if(titleRows.querySelectorAll('tbody tr').length!==1)throw Error('title search')
    titleRows.querySelectorAll('button')[2].click()
    await delay()
    if(state.active!=='titles'||value('headUid')!=='789'||value('headServer')!=='second')throw Error('title edit')
    el('titleFilter').value=''
    const panel=el('operationContent')
    async function syncCheck(index,scope,group=true,enabled=true){
      api=async path=>{
        if(path.endsWith('moderation-config'))return [{sync_group:group?'grp':null,sync_enabled:group&&enabled}]
        if(path.endsWith('ban-scope')){if(!scope)throw Error('offline');return scope}
        return []
      }
      panel.replaceChildren()
      const render=await operationPanels.sync({server:branches[index].id,host:panel})
      render()
      return panel.textContent
    }
    for(const i of [0,1]){
      const auto={scope:null,branches:[branches[1-i].name]}
      for(const [group,enabled] of [[true,true],[true,false],[false,false]]){
        const msg=await syncCheck(i,auto,group,enabled)
        if(!msg.includes(branches[i].name+' ↔ '+branches[1-i].name)||!msg.includes('双向自动同步')||/联动需要|没有可联动|默认仅封本服/.test(msg))throw Error('branch scope display')
      }
    }
    if(!(await syncCheck(0,{scope:{issue:true,names:['甲','乙']}})).includes('可选合作组封禁'))throw Error('optional cooperation')
    if(!(await syncCheck(0,{scope:null})).includes('没有可联动'))throw Error('no peers')
    const failed=await syncCheck(0,null)
    if(!failed.includes('暂时无法读取')||failed.includes('没有可联动'))throw Error('scope fetch failure')
    panel.replaceChildren()
    api=oldApi;state.view=oldView
    titleListState.data={groups:[],members:[{uid:'456',nickname:'测试',effective_title:[{text:'合作伙伴',color:'#33FFFF'}]}]}
    showTitleRows()
    if(!el('titleRows').textContent.includes('合作伙伴'))throw Error('title list')
    heads.data=null
    el('headText').value='合作伙伴'
    el('headText').dispatchEvent(new Event('input'))
    el('headGradient').click()
    for(const [slot,index] of [['headFirst',8],['headSecond',20]]){
      el(slot).click()
      el('headColors').children[index].click()
      const button=el(slot),hex=el(slot+'Hex').getBoundingClientRect()
      const swatch=button.nextElementSibling.getBoundingClientRect()
      if(!hex.width||hex.right>swatch.left&&hex.bottom>swatch.top)throw Error('overlap '+slot+' '+[hex.width,hex.right,swatch.left,hex.bottom,swatch.top])
    }
    if(el('headColor').value.toUpperCase()!==el('headColors').children[8].title.toUpperCase()||
       el('headEnd').value.toUpperCase()!==el('headColors').children[20].title.toUpperCase())throw Error('palette selection')
    el('titles').hidden=true
    el('tools').hidden=false
    el('home').hidden=true
    el('toolServer').add(new Option('测试服','local'))
    el('toolServer').value='local'
    const at=new Date(Date.now()-60000).toISOString()
    const ban={actor_name:'操作员甲',player:'997@classified',nickname:'测试玩家',at,kind:'ban',
      original:'语音频道发出巨大声音或不当语言 维权加群',english:'Excessively loud noises or inappropriate language in voice chat. Join the group to appeal.',
      expires:new Date(Date.parse(at)+5400000).toISOString(),can_revoke:true}
    state.active='tools'
    el('toolKind').add(new Option('处罚','penalties'))
    el('toolKind').value='penalties'
    const fixture=[ban,{...ban,expires:null,revoked:new Date().toISOString(),revoker_name:'测试解封人'},{...ban,can_revoke:false,english:null,translation_status:'failed'},
      {...ban,expires:at},{...ban,automatic:true,actor_name:null},
      {...ban,kind:'warning',source:'peer',server_name:'合作服'}]
    const page={rows:fixture,next:{id:'cursor-id',at:'2026-01-01T00:00:00.123456Z'}}
    const originalApi=api
    state.view.granted.push('ban.sync','ban.issue')
    const coop={issue:true,revoke:true,group:'group-a',servers:['local','other'],names:['示例分服1服','示例分服2服']}
    api=async path=>path.endsWith('/ban-scope')?{scope:coop}:originalApi(path)
    el('penaltyForm').hidden=false
    await loadBanScope('toolBanScope','local',true)
    const pick=el('toolBanScope')
    if(!pick.textContent.includes('示例分服2服')||selectedBanScope('toolBanScope','local').cooperation)throw Error('default scope')
    pick.querySelector('input').click()
    if(selectedBanScope('toolBanScope','local').cooperation.servers.length!==2||pick.scrollWidth>pick.clientWidth+1)throw Error('linked scope')
    renderTool('penalties',{rows:[{...ban,coop_batch:'batch',coop_group:coop.group}]},'local')
    for(const s of ['合作组封禁','仅本服解封','合作组解封'])if(!el('toolRows').textContent.includes(s))throw Error('missing '+s)
    await loadBanScope('toolBanScope','local',false)
    if(selectedBanScope('toolBanScope','local').cooperation)throw Error('scope reset')
    state.view.granted=['penalty.read','ban.revoke']
    api=async(path,...args)=>{
        if(!path.includes('/penalties?browse=1'))return originalApi(path,...args)
        const p=new URL(path,location.href).searchParams
        if(p.has('beforeAt')){
            if(p.get('beforeAt')!==page.next.at||p.get('beforeId')!==page.next.id)throw Error('cursor')
            return {rows:[fixture[3]]}
        }
        if(p.get('status'))return {rows:p.get('q')==='997'?[fixture[p.get('status')==='failed'?2:1]]:[]}
        return page
    }
    renderTool('penalties',page,'local')
    const visible=()=>[...el('toolRows').querySelectorAll('tbody tr')]
    let rows=visible()
    const includes=(i,s)=>rows[i].textContent.includes(s)
    if(!includes(0,'操作员甲')||!includes(0,'解除封禁')||!includes(0,'1小时30分钟')||
      !includes(0,timeLabel(ban.expires))||!includes(0,'全局档案')||!includes(1,'原定永久')||
      !includes(1,'已解封')||includes(1,'解除封禁')||!includes(2,'无解除封禁权限')||
      !includes(3,'已到期')||!includes(4,'警告规则自动处置')||!includes(5,'来源服撤销'))throw Error('penalty content')
    if(el('toolRows').scrollWidth>el('toolRows').clientWidth+2)throw Error('penalty overflow')
    el('penaltyReason').value='draft'
    el('recordNext').click();await delay()
    if(visible().length!==1||!el('recordNext').disabled)throw Error('next page')
    el('recordPrev').click();await delay()
    if(visible().length!==6||el('penaltyReason').value!=='draft')throw Error('previous page or draft')
    el('recordSearch').value='997'
    el('recordStatus').value='revoked'
    el('recordStatus').dispatchEvent(new Event('change'))
    await delay()
    if(visible().length!==1||!visible()[0].textContent.includes('测试解封人'))throw Error('revoked filter')
    el('recordStatus').value='failed'
    el('recordStatus').dispatchEvent(new Event('change'))
    await delay()
    if(visible().length!==1||visible()[0].textContent.includes('重新翻译')!==small)throw Error('translation retry permissions')
    el('clearRecordFilters').click()
    await delay()
    rows=visible()
    if(rows.length!==6)throw Error('clear filters')
    api=originalApi
    if(small){
      for(const width of [300,260,220,360]){
        el('toolRows').style.width=width+'px'
        const row=rows[1]
        const reason=row.querySelector('.penalty-original').clientWidth
        const date=row.cells[4].clientWidth
        if(reason<width-45||date<width-45)throw Error('narrow card '+[width,reason,date].join('/'))
        if(row.scrollWidth>row.clientWidth+1)throw Error('card overflow')
      }
      el('toolRows').style.width=''
    }
    rows[1].scrollIntoView({block:'start',behavior:'instant'})
    window.scrollBy({top:-12,behavior:'instant'})
    document.title=JSON.stringify([ok,translated,swapped,mobile,fit,!$('Dialog').open&&!$('Key').value&&!$('Text').value])
  }catch(e){document.title='Error '+e.message}
},300))
`
let admin=false
let withMenu=true
let posted
let disconnected=false
const missing=new Set()
const server=createServer(async(req,res)=>{
  const p=new URL(req.url,'http://localhost').pathname
  const json=x=>{res.setHeader('Content-Type','application/json');res.end(JSON.stringify(x))}
  if(disconnected&&/^\/(?:api|workspace)\//.test(p)){
    res.statusCode=503
    return json({error:'中心暂时不可用'})
  }
  if(p==='/workspace/admin/overview'&&withMenu&&req.headers.referer?.includes('/v2/'))return json({workspace:{name:'演示空间',owns:true},name:'测试服主',role:'owner',servers:[{id:'local',name:'测试服',game_kind:'classified'}],granted:['live.read','penalty.read','ban.issue']})
  if(p==='/workspace/admin/v2/live')return json({actor:'test',role:'owner',name:'服主',workspace:'测试',scope:'demo',
    permissions:['live.read','ban.issue','ban.sync','ban.revoke','penalty.read'],
    servers:[{id:'local',name:'示例分服1服',connected:true,seen:new Date().toISOString(),ttl:20000,boot:'boot',
      latencySupported:true,players:[
        {uid:'891021',latencyMs:57,nickname:'测试玩家',session:'session',team:'MTF',role:'Guard',location:'档案室',isProtected:false,ambiguous:false},
        {uid:'891022',nickname:'测试玩家',session:'session2',team:'SCP',role:'SCP-096',location:'收容室',isProtected:true,ambiguous:false},
        {uid:'891023',nickname:'891021',session:'session3',team:null,isProtected:false,ambiguous:false},
        {uid:'891024',nickname:'长昵称很长很长很长很长的示例玩家',session:'session4',team:null,isProtected:false,ambiguous:true}
      ]}]})
  if(p==='/workspace/admin/v2/players')return json({more:false,rows:[{uid:'891021',server_id:'local',server_name:'示例分服1服',nickname:'测试玩家',warnings:2,bans:0,status:'online',last_seen:'2027-01-01T00:00:00Z'}]})
  if(p==='/api/servers/local/ban-scope')return json({scope:{issue:true,revoke:true,group:'group-a',servers:['local','other'],names:['示例分服1服','示例分服2服']}})
  if(p==='/api/servers/local/templates'||p==='/api/servers/local/durations')return json([])
  if(p==='/api/servers/local/penalties'){
    let body=''
    for await(const chunk of req)body+=chunk
    posted=JSON.parse(body)
    return json({id:'test-ban'})
  }
  if(p==='/workspace/admin/languages')return json({languages:{en:'英语',zh:'简体中文',ja:'日语',fr:'法语',acm:'美索不达米亚阿拉伯语'},admin,editable:admin,configured:!admin})
  if(p==='/workspace/admin/translate')return json({translatedText:'Bonjour'})
  if(p==='/workspace/admin/translation-settings')return json({translatedText:'Hello'})
  if(p==='/workspace/admin/translation-retry/local')return json({queued:1})
  if(!/^\/(vendor\/cap\/|features\/|v2\/(assets\/)?)?[\w.-]+\.(js|html|css)$/.test(p)){res.writeHead(401);return res.end()}
  try{
    const content=await readFile(join(web,p),'utf8')
    res.setHeader('Content-Type',(p.endsWith('.js')?'text/javascript':p.endsWith('.css')?'text/css':'text/html')+'; charset=utf-8')
    res.end(p==='/workspace.html'&&!disconnected?content.replace('</body>','<script>'+probe+'</script></body>'):content)
  }catch{missing.add(p);res.writeHead(404);res.end()}
})
await new Promise(r=>server.listen(0,'127.0.0.1',r))
const profile=resolve(scratch,randomUUID())
const desktop=spawn(edge,['--headless=new','--no-first-run','--disable-gpu','--disable-extensions','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{windowsHide:true,stdio:'ignore'})
let socket
try{
  let page
  for(let i=0;i<60&&!page;i++){
    await wait(100)
    try{
      const port=parseInt(await readFile(join(profile,'DevToolsActivePort'),'utf8'))
      const pages=await (await fetch('http://127.0.0.1:'+port+'/json')).json()
      page=pages.find(p=>p.type==='page')
    }catch{}
  }
  socket=new WebSocket(page.webSocketDebuggerUrl)
  await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject})
  let id=0
  const cdp=(method,params={})=>new Promise((resolve,reject)=>{
    socket.onmessage=({data})=>{
      const packet=JSON.parse(data)
      if(packet.id===id)packet.error?reject(Error(packet.error.message)):resolve(packet.result)
    }
    socket.send(JSON.stringify({id:++id,method,params}))
  })
  for(const width of [360,390,320,1280,1600]){
    admin=width>=700
    withMenu=width!==390
    await cdp('Emulation.setEmulatedMedia',{features:[{name:'prefers-color-scheme',value:width===360||width===1600?'light':'dark'}]})
    await cdp('Emulation.setDeviceMetricsOverride',{width,height:844,mobile:!admin,deviceScaleFactor:1})
    await cdp('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+'/workspace.html?width='+width})
    let title
    for(let i=0;i<60;i++){
      await wait(100)
      title=(await cdp('Runtime.evaluate',{expression:'document.title'})).result.value
      if(title?.startsWith('[')||title?.startsWith('Error '))break
    }
    const {data}=await cdp('Page.captureScreenshot',{format:'png'})
    await writeFile(join(scratch,'card-'+width+'.png'),Buffer.from(data,'base64'))
    console.log(width,title)
    assert.deepEqual(JSON.parse(title),[true,true,true,true,true,true])
    posted=undefined
    await cdp('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+'/v2/index.html'})
    const evaluate=async expression=>(await cdp('Runtime.evaluate',{expression,returnByValue:true})).result.value
    for(const selector of ['#roster .actions button','dialog .coop-choice input']){
      for(let i=0;i<50&&!await evaluate('!!document.querySelector("'+selector+'")');i++)await wait(100)
      assert.equal(await evaluate('!!document.querySelector("'+selector+'")'),true,selector)
      if(selector.startsWith('#'))assert.equal(await evaluate("document.querySelector('#roster tr[data-uid=\"891021\"]')?.textContent.includes('测试玩家') && !document.querySelector('#roster').textContent.includes('57 ms')"),true)
      if(selector.startsWith('#')){
        if(withMenu)for(let i=0;i<30&&!await evaluate('!!document.querySelector(".quick-dock")');i++)await wait(100)
        await writeFile(join(scratch,'players-'+width+'.png'),Buffer.from((await cdp('Page.captureScreenshot',{format:'png'})).data,'base64'))
        if(withMenu&&!admin){
          const uncovered=row=>'document.querySelector("#roster tr:'+row+'-child .actions").getBoundingClientRect().bottom <= document.querySelector(".quick-dock").getBoundingClientRect().top'
          assert.equal(await evaluate(uncovered('first')),true,'first actions above dock')
          await evaluate('window.scrollTo({top:document.body.scrollHeight,behavior:"instant"})')
          assert.equal(await evaluate(uncovered('last')),true,'last actions above dock')
          await evaluate('window.scrollTo({top:0,behavior:"instant"})')
        }
        assert.equal(await evaluate('document.documentElement.scrollWidth<=innerWidth && document.querySelectorAll("#roster .namesake").length===2 && document.querySelector("[data-uid=\\"891022\\"] .actions button").disabled'),true,'roster fit and identity')
        for(const [term,expected] of [['891021','891021,891023'],['UID 891021','891021'],['1服 收容室','891022'],['guard','891021']]){
          await evaluate('(()=>{const input=document.querySelector("#query");input.value='+JSON.stringify(term)+';input.dispatchEvent(new Event("input"))})()')
          assert.equal(await evaluate('[...document.querySelectorAll("#roster tr")].map(row=>row.dataset.uid).join()'),expected,term)
        }
        await evaluate('location.hash="#/players"')
        for(let i=0;i<30&&!await evaluate('!!document.querySelector("[data-player] .nick")');i++)await wait(100)
        assert.equal(await evaluate('document.documentElement.scrollWidth<=innerWidth&&document.querySelector("[data-player] .nick")?.textContent==="测试玩家"'),true,'directory fits')
        await writeFile(join(scratch,'directory-'+width+'.png'),Buffer.from((await cdp('Page.captureScreenshot',{format:'png'})).data,'base64'))
        await evaluate('location.hash="#/live"')
        for(let i=0;i<30&&!await evaluate('!!document.querySelector("#query")');i++)await wait(100)
        assert.equal(await evaluate('document.querySelector("#query").value'),'guard')
        await evaluate('document.querySelector("'+selector+'").click()')
      }
    }
    assert.equal(await evaluate(`(()=>{
      const d=document.querySelector('dialog'),c=d.querySelector('.coop-choice input')
      if(c.checked||!d.textContent.includes('示例分服2服')||d.scrollWidth>d.clientWidth+2)return false
      c.click()
      for(const [id,text] of [['#actionDuration input','1d30h'],['input[maxlength="180"]','联动测试']]){
        const el=d.querySelector(id);el.value=text;el.dispatchEvent(new Event('input'))
      }
      return true
    })()`),true)
    await wait(100)
    await writeFile(join(scratch,'cooperation-'+width+'.png'),Buffer.from((await cdp('Page.captureScreenshot',{format:'png'})).data,'base64'))
    await evaluate("document.querySelector('dialog form').requestSubmit()")
    for(let i=0;i<30&&!posted;i++)await wait(100)
    assert.deepEqual(posted?.cooperation.servers,['local','other'])
    assert.equal(posted.player,'891021')
    console.log('PASS: cooperation scope in player dialog',width)
  }
  disconnected=true
  await cdp('Network.enable')
  await cdp('Network.setCacheDisabled',{cacheDisabled:true})
  for(const path of ['/workspace.html','/v2/index.html','/v2/fleet.html','/v2/audit.html']){
    await cdp('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+path})
    let ready=false
    for(let i=0;i<60&&!ready;i++){
      await wait(100)
      const expression='location.pathname==='+JSON.stringify(path)+' && document.readyState==="complete" && document.body.innerText.includes("中心暂时不可用") && !document.querySelector("#roster")'
      ready=(await cdp('Runtime.evaluate',{expression})).result.value
    }
    assert.ok(ready,'Local UI without center API '+path)
    console.log('PASS: local UI shows API outage',path)
  }
  assert.deepEqual([...missing],[])
}finally{socket?.close();desktop.kill();server.close()}
