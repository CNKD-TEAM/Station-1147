// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
const scope = new URL(location.href).searchParams.get('scope');
const modules = {
  home: ['工作台', '◫', '查看当前权限、节点状态与待办', ['dashboard']],
  fleet: ['服与节点', '▤', '查看节点心跳和游戏插件回执', ['platformInventory']],
  onboarding: ['接入新服', '+', '创建逻辑服并签发部署凭据', ['platformOnboarding']],
  live: ['游戏管理', '◎', '查看在线玩家，发送游戏指令', ['livePanel']],
  penalties: ['警告与处罚', '⚑', '登记处罚，查询处理记录', ['penaltyEditor', 'penaltyHistory']],
  rules: ['警告规则', '≡', '配置阈值、默认理由和翻译', ['rulesPanel', 'templates', 'settings']],
  proposals: ['封禁提案', '⇥', '将本服封禁提交中心审核', ['proposals']],
  reviews: ['全局封禁审核', '◇', '查看证据并审理跨服封禁提案', ['reviewPanel']],
  appeals: ['申诉工单', '▣', '查看并回复权限范围内的申诉', ['appealPanel']],
  identities: ['身份组与头衔', '◈', '设置原生权限、身份组与彩色头衔', ['identityPanel']],
  members: ['成员与合作', '♧', '授权本服管理员和管理合作同步', ['membershipPanel', 'cooperationPanel']],
  notices: ['公告', '◌', '面向玩家与服务器发布公告', ['noticePanel']],
  logs: ['日志与审计', '≣', '查询游戏事件和审查审计日志', ['gameLogs', 'auditPanel', 'reviewAudit']],
  operations: ['进程与更新', '↻', '查看守护状态及安排签名更新', ['operations']],
  governance: ['申诉与封禁设置', '⚙', '配置全局封禁提示和申诉渠道', ['governanceSettings']]
};
for (const [key, [, , , panels]] of Object.entries(modules)) {
  for (const id of panels) $(id).dataset.module = key;
}

const signInCopy = {
  platform: ['中心控制台登录', '使用中心审核员或平台管理员凭据。'],
  server: ['服主管理登录', '使用服主或高管凭据管理获授权的逻辑服。']
};
if (signInCopy[scope]) {
  [$('signTitle').textContent, $('signDescription').textContent] = signInCopy[scope];
  document.querySelector('[data-scope="' + scope + '"]').setAttribute('aria-current', 'page');
}

let activeModule = 'home';
let visibleModules = [];
let centerAccount;
let platformData;
let platformRequest;

function activateConsole(me) {
  centerAccount = me;
  const platformAccess = me.platform && scope !== 'server';
  const hasServers = servers.length > 0;
  $('platformInventory').hidden = $('platformOnboarding').hidden = !platformAccess;
  $('serverSelector').hidden = !hasServers;
  $('accountName').textContent = me.name || '当前管理员';
  $('workspaceContext').textContent = hasServers
    ? (servers.find(server => server.id === v('servers'))?.role === 'owner' ? '服主工作台' : '高管工作台')
    : platformAccess ? '中心平台管理员' : '中心审核员';
  $('signIn').hidden = true;
  $('consoleNav').hidden = $('consoleContent').hidden = false;
  document.body.classList.add('signed-in');
  if (platformAccess) loadPlatform().catch(error => message(error.message));
  updateNavigation();
}

function updateNavigation() {
  visibleModules = Object.keys(modules).filter(key =>
    modules[key][3].some(id => !$(id).hidden && !$(id).closest('[hidden]'))
  );
  if (!visibleModules.includes(activeModule)) activeModule = 'home';
  $('moduleNav').replaceChildren(...visibleModules.map(key => moduleButton(key)));
  $('quickLinks').replaceChildren(...visibleModules.filter(key =>
    ['fleet', 'onboarding', 'live', 'penalties', 'reviews', 'appeals', 'logs', 'identities'].includes(key))
    .map(key => moduleButton(key, true)));
  showModule(activeModule);
  renderMetrics();
}

function moduleButton(key, shortcut = false) {
  const [name, symbol, description] = modules[key];
  const button = document.createElement('button');
  const icon = document.createElement('span');
  icon.className = 'nav-icon';
  icon.setAttribute('aria-hidden', 'true');
  icon.textContent = symbol;
  const label = document.createElement('span');
  label.textContent = name;
  if (shortcut) {
    const help = document.createElement('small');
    help.textContent = description;
    label.append(help);
    button.className = 'shortcut';
  }
  button.append(icon, label);
  button.dataset.openModule = key;
  button.onclick = () => {
    message('');
    showModule(key);
    loadModule(key).catch(error => message(error.message));
    window.scrollTo(0, 0);
  };
  return button;
}

function showModule(key) {
  activeModule = key;
  $('workspaceTitle').textContent = modules[key][0];
  $('workspaceTitle').focus({preventScroll: true});
  for (const element of document.querySelectorAll('[data-module]')) {
    element.toggleAttribute('data-inactive', element.dataset.module !== key);
    if (element.tagName === 'DETAILS' && element.dataset.module === key) element.open = true;
  }
  for (const button of $('moduleNav').children) {
    if (button.dataset.openModule === key) button.setAttribute('aria-current', 'page');
    else button.removeAttribute('aria-current');
  }
}

async function loadModule(key) {
  if (key === 'fleet') await loadPlatform();
  if (key === 'reviews') await reviewList();
  if (key === 'appeals') await loadAppeals();
  if (key === 'governance') {
    const settings = await api('reviews/settings');
    $('permanentMessage').value = settings.permanent;
    $('temporaryMessage').value = settings.temporary;
    $('appealGroup').value = settings.appeal_group;
  }
}

function badge(text, color) {
  const span = document.createElement('span');
  span.className = 'badge ' + color;
  span.textContent = text;
  return span;
}

function renderMetrics() {
  const rows = platformData?.servers;
  const selected = servers.find(server => server.id === v('servers'));
  const current = selected?.last_poll && Date.now() - Date.parse(selected.last_poll) < 30000;
  const metrics = rows ? [
    ['纳管逻辑服', rows.length],
    ['节点在线', rows.filter(server => server.node_online).length],
    ['待审封禁提案', platformData.totals.proposals],
    ['待处理申诉', platformData.totals.appeals]
  ] : selected ? [
    ['当前逻辑服', selected.name],
    ['节点连接', current ? '在线' : selected.last_poll ? '心跳超时' : '待接入'],
    ['管理角色', selected.role === 'owner' ? '服主' : '高管']
  ] : [['管理角色', centerAccount?.platform ? '平台管理员' : '中心审核员']];
  $('metrics').replaceChildren(...metrics.map(([label, value]) => {
    const block = document.createElement('div');
    const name = document.createElement('span');
    const number = document.createElement('strong');
    name.textContent = label;
    number.textContent = value;
    block.append(name, number);
    return block;
  }));
}

async function loadPlatform() {
  if (platformRequest) return platformRequest;
  platformRequest = api('platform/overview').then(data => {
    platformData = data;
    const rows = data.servers.map(server => {
      const row = document.createElement('tr');
      const name = document.createElement('strong');
      name.textContent = server.name;
      const subtitle = document.createElement('small');
      subtitle.textContent = (server.game_kind === 'classified' ? 'Classified Site' : 'Secret Laboratory') + ' · ' + server.id;
      subtitle.className = 'server-id';
      const type = server.process_owner === 'platform' ? '平台托管' : server.process_owner === 'managed' ? '节点守护' : '';
      const node = badge(server.node_online ? '在线' : server.last_poll ? '心跳超时' : '待接入', server.node_online ? 'good' : 'muted');
      const game = badge(server.game_online ? '回执正常' : '等待回执', server.game_online ? 'good' : 'muted');
      const values = [[name, subtitle], [node], [game], [server.plugin_version || '—'], [server.last_poll ? new Date(server.last_poll).toLocaleString() : '—']];
      if (type) values[0].push(badge(type, 'muted'));
      const labels = ['逻辑服', '节点连接', '游戏回执', '插件版本', '最近心跳'];
      for (const [index, entries] of values.entries()) {
        const cell = document.createElement('td');
        cell.dataset.label = labels[index];
        cell.append(...entries);
        row.append(cell);
      }
      return row;
    });
    if (!rows.length) {
      const row = document.createElement('tr');
      const cell = document.createElement('td');
      cell.colSpan = 5;
      cell.textContent = '暂未登记逻辑服';
      row.append(cell);
      rows.push(row);
    }
    $('fleetRows').replaceChildren(...rows);
    renderMetrics();
  }).finally(() => { platformRequest = null; });
  return platformRequest;
}

const changeServer = $('servers').onchange;
$('servers').onchange = async () => {
  try {
    await changeServer();
    updateNavigation();
  } catch (error) { message(error.message); }
};

$('workspaceTitle').tabIndex = -1;
btn('saveGovernanceSettings', async () => {
  await api('reviews/settings', {permanent:v('permanentMessage'), temporary:v('temporaryMessage'),
    appealGroup:v('appealGroup')});
  message('已保存全局封禁与申诉配置');
});

let pendingRegistration;
btn('registerServer', async () => {
  if (!$('issuedCredentials').hidden) throw Error('请先保存并清除上一组凭据');
  const name = v('registerName').trim();
  const ownerName = v('registerOwner').trim();
  if (!name || !ownerName) throw Error('请填写服务器名称和首任服主');
  const data = {name, ownerName, game:v('registerGame')};
  const key = JSON.stringify(data);
  if (pendingRegistration?.key !== key) pendingRegistration = {key, id:crypto.randomUUID()};
  if (!await StationFeedback.decide('登记并签发','将为「'+name+'」签发接入凭据。首任服主为 '+ownerName+'。')) return;
  const result = await api('platform/servers', {...data, serverId:pendingRegistration.id});
  pendingRegistration = null;
  $('issuedServer').value = result.serverId;
  $('issuedOwner').value = result.ownerToken;
  $('issuedNode').value = result.nodeToken;
  $('issuedCredentials').hidden = false;
  for (const id of ['registerName', 'registerOwner']) $(id).value = '';
  message('新逻辑服已登记');
  await loadPlatform();
});

btn('closeCredentials', () => {
  for (const id of ['issuedServer', 'issuedOwner', 'issuedNode']) $(id).value = '';
  $('issuedCredentials').hidden = true;
});
