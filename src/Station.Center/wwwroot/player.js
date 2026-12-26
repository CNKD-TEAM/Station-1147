// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
const el = id => document.getElementById(id);
const notice = text => el('notice').textContent = text;
const date = value => new Date(value).toLocaleString('zh-CN');
const label = record => record.kind === 'warning' ? '警告' : record.global ? '站点全局封禁' : '本服务器封禁';
let token = '';
let retry;
let online = false;

async function request(path, data) {
    const response = await fetch('/api/player/' + path, {
        method: data ? 'POST' : 'GET',
        headers: { Authorization: 'Bearer ' + token, 'Content-Type': 'application/json' },
        body: data ? JSON.stringify(data) : undefined,
        signal: AbortSignal.timeout(8000)
    });
    if (!response.ok) {
        const detail = await response.json().catch(() => ({}));
        throw Error(detail.error || (response.status === 401 ? '凭据无效' : '操作失败 ' + response.status));
    }
    return response.json();
}

function list(id, rows, empty, format) {
    const nodes = rows.map(row => {
        const item = document.createElement('article');
        item.textContent = format(row);
        return item;
    });
    el(id).replaceChildren(...(nodes.length ? nodes : [document.createTextNode(empty)]));
}

function availability(value) {
    online = value;
    el('send').disabled = !online || !el('penalty').value;
}

async function refresh() {
    availability(false);
    let profile, servers;
    try {
        [profile, servers] = await Promise.all([request('profile'), request('servers')]);
    } catch (error) {
        if (!el('workspace').hidden) notice('同步失败。可继续查看当前页面上的记录。' + error.message);
        else notice(error.message);
        return;
    }
    el('sign-in').hidden = true;
    el('workspace').hidden = false;
    el('who').textContent = profile.player;
    el('last-sync').textContent = '最后同步 ' + date(Date.now());
    el('appeal-group').textContent = '申诉渠道 · ' + profile.appealGroup;
    list('announcements', profile.announcements || [], '当前暂无公告', n =>
        n.title + ' · ' + (n.server || n.server_group || '全站') + '\n' + n.body + '\n有效至 ' + date(n.expires));
    list('servers', servers, '暂无服务器', s => s.name + ' · ' + (s.online ? '在线' : '离线'));
    const states = { active: '有效', expired: '已到期', revoked: '已撤销' };
    list('history', profile.history, '暂无处罚记录', p =>
        label(p) + ' · ' + p.server + ' · ' + states[p.status] + '\n' + date(p.at) +
        (p.expires ? ' 至 ' + date(p.expires) : '') + '\n' + p.original +
        (p.english ? '\n【机器自动翻译，仅供参考】\n' + p.english : ''));
    list('appeals', profile.appeals, '暂无申诉', a =>
        date(a.created) + ' · ' + (a.status === 'pending' ? '待处理' : '已处理') +
        '\n' + a.body + (a.decision ? '\n处理意见 · ' + a.decision : ''));
    const previous = el('penalty').value;
    const open = new Set(profile.appeals.filter(a => a.status === 'pending').map(a => a.penalty_id));
    el('penalty').replaceChildren(...profile.history.filter(p => !open.has(p.id)).map(p =>
        new Option(label(p) + ' · ' + date(p.at) + ' · ' + p.original.slice(0, 42), p.id, false, p.id === previous)));
    availability(true);
}
function button(id, callback) {
    el(id).onclick = async () => {
        el(id).disabled = true;
        notice('');
        try { await callback(); }
        catch (error) { notice(error.message); }
        finally {
            if (id === 'send') availability(online);
            else el(id).disabled = false;
        }
    };
}

button('login', async () => {
    token = el('token').value.trim();
    await refresh();
    if (!el('workspace').hidden) el('token').value = '';
});
button('refresh', refresh);
button('logout', () => location.reload());
button('send', async () => {
    const payload = { penaltyId: el('penalty').value, reason: el('reason').value };
    if (!payload.reason.trim()) throw Error('请填写申诉说明');
    const key = JSON.stringify(payload);
    if (retry?.key !== key) retry = { key, id: crypto.randomUUID() };
    await request('appeals', { ...payload, requestId: retry.id });
    retry = null;
    el('reason').value = '';
    await refresh();
    if (online) notice('申诉已提交');
});
el('penalty').onchange = () => availability(online);
window.addEventListener('offline', () => {
    availability(false);
    if (!el('workspace').hidden) notice('当前已离线，页面保留上次查看的记录。');
});

