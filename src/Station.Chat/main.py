# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
"""Station 1147 group queries. Read-only queries with local QQBot permissions."""
ENDPOINT = 'https://station.example.org/bot/v1/query'


def clean(text):
    return ' '.join(str(text or '').split())[:32].replace('@', '＠')


def render(data, command, page):
    title = clean(data.get('name'))
    if command == 'rank':
        title += ' · 近%d天管理在线时长' % data['days']
        rows = []
        for i, item in enumerate(data['rows'], 1):
            seconds = int(item['seconds'])
            who = clean(item.get('label') or item.get('nickname') or '未命名成员')
            rows.append('%02d   %s   %d小时%02d分%02d秒' %
                        (i, who[:16], seconds // 3600, seconds // 60 % 60, seconds % 60))
        return title, rows or ['尚未添加管理成员']
    if not data.get('online'):
        return title, ['暂未收到近期游戏心跳']
    state = {'started': '进行中', 'waiting': '等待开局', 'unavailable': '启动中'}
    rows = ['在线 %d 人   ·   回合 %s' % (data['count'], state.get(data.get('round'), '未知'))]
    if command != 'round' and data['count']:
        pages = (data['count'] + 19) // 20
        if page > pages:
            return title, ['页码超出范围，共 %d 页' % pages]
        rows[0] += '   ·   第%d/%d页' % (page, pages)
        for i, player in enumerate(data['players'][(page-1)*20:page*20], (page-1)*20+1):
            rows.append('%02d   %s%s' % (i, clean(player.get('nickname') or '匿名玩家'),
                                       '  [管理]' if player.get('staff') else ''))
    return title, rows


def card(group, title, rows):
    try:
        import base64
        import io
        from PIL import Image, ImageDraw, ImageFont
        for face in ('NotoSansCJK-Regular.ttc', 'msyh.ttc', 'simhei.ttf', 'wqy-zenhei.ttc'):
            try:
                font = ImageFont.truetype(face, 26)
                break
            except OSError:
                continue
        else:
            return False
        img = Image.new('RGB', (1000, 110 + len(rows)*50), '#0c172a')
        draw = ImageDraw.Draw(img)
        draw.text((28, 25), title[:35], fill='#72dafa', font=font)
        for i, row in enumerate(rows):
            top = 82 + i*50
            if not i % 2:
                draw.rectangle((18, top, 982, top+49), fill='#182c47')
            draw.text((32, top+6), row[:36], fill='#f1f6ff', font=font)
        stream = io.BytesIO()
        img.save(stream, format='PNG')
        payload = base64.b64encode(stream.getvalue()).decode('ascii')
        return bool(send_image_base64(group, payload, 'group').get('success'))
    except Exception:
        return False


import time
import re

PREFIX = 'station2:'
ROLES = ('副主', '群主', '管理')
AUTH_HELP = """授权系统
查询授权 · 群管状态
主人可用
授权群 30 [备注] / 授权群 90天 / 授权群 永久
指定群 群ID 30天 [备注]
撤销授权 [群ID]
查询所有群授权 [页码]（私聊）
主人、副主、群主可用
群管 开启 / 群管 关闭"""
ROLE_HELP = """权限系统
我的身份 · 权限列表 · 身份查询 @成员
主人可用
添加副主 / 删除副主 / 副主列表
添加群主 / 删除群主 / 群主列表
添加管理 / 删除管理 / 管理列表
增删时请 @成员 或填写 OpenID。
主人 > 副主 > 群主 > 管理 > 成员"""
HELP = """站点 1147 · 只读查询
服务器列表（查看本服主的所有服）
1服 · 1服 玩家 2 · 1服 回合 · 1服 时长 7
权限系统 · 授权系统 · 我的标识 · 群标识"""


def valid(value):
    return bool(re.fullmatch(r'[a-zA-Z0-9_-]{1,128}', value))


def read(group):
    return storage_get_fresh(PREFIX + group, None)


def save(group, old, value):
    key = PREFIX + group
    version = (old or {}).get('_version', 0)
    value['_version'] = version + 1
    if old is None:
        result = storage_set_if_absent(key, value)
    else:
        result = storage_compare_and_set(key, version, value)
    if not result.get('success'):
        raise ValueError('storage conflict')


def active(record):
    return bool(record and (record['until'] == -1 or record['until'] > time.time()))


def expiry(record):
    if not record or record['until'] == 0:
        return '未授权'
    if record['until'] == -1:
        return '永久'
    when = time.strftime('%Y年%m月%d日 %H:%M', time.gmtime(record['until'] + 28800))
    return ('到期时间 ' if active(record) else '已过期 ') + when + '（北京时间）'


def role(record, user):
    if is_owner(user):
        return '主人'
    return (record or {}).get('roles', {}).get(user, '成员')


def target_id(msg, args):
    raw = msg.get('raw_data') or {}
    if not args:
        quoted = (raw.get('referenced_message') or {}).get('author') or {}
        return str(quoted.get('member_openid') or quoted.get('id') or '')
    if len(args) != 1:
        return ''
    match = re.fullmatch(r'<@!?([A-Za-z0-9_-]+)>', args[0])
    if match:
        return match.group(1)
    if args[0].startswith('@'):
        mentions = raw.get('mentions') or []
        if len(mentions) == 1:
            return str(mentions[0].get('member_openid') or mentions[0].get('id') or '')
        return ''
    return args[0]


def authorize(group, words):
    cmd = words[0]
    if cmd == '查询所有群授权':
        if group:
            return '请主人私聊机器人查询所有群授权。'
        page = int(words[1]) if len(words)==2 and re.fullmatch('[1-9][0-9]{0,3}', words[1]) else 1
        keys = sorted(k for k in storage_keys(PREFIX + '%') if k.startswith(PREFIX))
        rows = []
        for key in keys[10*(page-1):10*page]:
            gid = key[len(PREFIX):]
            rows.append(gid + ' · ' + expiry(read(gid)))
        return '群授权 第%d页 / 共%d条\n' % (page, len(keys)) + ('\n'.join(rows) or '暂无记录')
    args = words[1:]
    if (cmd == '指定群' and not args) or (cmd == '撤销授权' and len(args)>1):
        return AUTH_HELP
    if cmd == '指定群' or (cmd == '撤销授权' and args):
        group, args = args[0], args[1:]
    if not valid(group):
        return '请在目标群操作，或使用「指定群 群ID 30天」。'
    old = read(group)
    if cmd == '撤销授权':
        if not old:
            return '该群尚未授权。'
        save(group, old, {'until':0, 'enabled':False, 'roles':{}})
        return '已撤销群授权并清除本群角色\n群ID ' + group
    if not args:
        return AUTH_HELP
    note = clean(' '.join(args[1:])) or '无'
    if args[0] == '永久':
        until, days = -1, '授权类型 永久'
    elif re.fullmatch(r'[1-9][0-9]{0,3}天?', args[0]):
        n = int(args[0].rstrip('天'))
        until, days = int(time.time()) + n*86400, '授权天数 %d 天' % n
    else:
        return '请填写 1 到 9999 天或永久。'
    record = dict(old) if active(old) else {'roles':{}, 'enabled':True}
    record.update({'until':until, 'note':note})
    save(group, old, record)
    return ('本群' if cmd == '授权群' else '指定群') + '授权成功\n群ID ' + group + '\n' + days + (
        '\n' + expiry(record) if until != -1 else '') + '\n备注 ' + note


def request_api(body):
    secret = str(get_config('api_key', '')).strip()
    url = str(get_config('endpoint', ENDPOINT)).strip()
    if not re.fullmatch('owner_[0-9A-Fa-f]{64}', secret) or not re.fullmatch(
            r'https://[A-Za-z0-9.-]+(:[0-9]+)?/bot/v1/query', url):
        raise ValueError('configuration')
    response = http.post(url, json_data=body, headers={'Authorization': 'Bearer ' + secret}, timeout=8)
    if not response.get('success') or response.get('status_code',200) != 200:
        raise ValueError('unavailable')
    return response['data']


def handle(msg, words, group, sender):
    cmd = words[0]
    owner = is_owner(sender)
    if cmd in ('授权群', '指定群', '撤销授权', '查询所有群授权'):
        return authorize(group, words) if owner else '仅机器人主人可修改或列出群授权。'
    if cmd == '群标识':
        return group or '请在群内发送。'
    if cmd == '我的标识':
        return sender
    if cmd == '授权系统':
        return AUTH_HELP
    if cmd in ('权限系统', '权限列表'):
        return ROLE_HELP
    if cmd == '服务器帮助':
        return HELP
    record = read(group) if group else None
    if cmd in ('查询授权', '群管状态'):
        if not group:
            return '请在群内查询。'
        return '群ID ' + group + '\n' + expiry(record) + '\n群管 ' + (
            '开启' if active(record) and record.get('enabled') else '关闭') + '\n备注 ' + (record or {}).get('note','无')
    if cmd == '我的身份':
        return '当前身份 ' + role(record if active(record) else None, sender)
    if (group and not active(record)) or (not group and not owner):
        return '本群未授权或已到期，请联系机器人主人。' if group else '请在已授权群使用。'
    if cmd == '群管':
        if not group or words[1:] not in (['开启'], ['关闭']):
            return AUTH_HELP
        if role(record, sender) not in ('主人', '副主', '群主'):
            return '需要主人、副主或群主权限。'
        save(group, record, dict(record, enabled=words[1]=='开启'))
        return '本群查询已' + words[1]
    if cmd in ('身份查询','查询身份','查看身份','成员信息','查管理'):
        user = target_id(msg, words[1:])
        return '身份 ' + role(record,user) if group and valid(user) else '请在群内 @成员 或填写 OpenID。'
    if cmd in ROLE_COMMANDS:
        if not owner or not group:
            return '仅主人可在已授权群管理角色。'
        roles = dict(record.get('roles', {}))
        if cmd.endswith('列表'):
            return cmd + '\n' + ('\n'.join(k for k in roles if roles[k]==cmd[:-2]) or '暂无成员')
        user = target_id(msg, words[1:])
        if not valid(user) or is_owner(user):
            return '请 @非主人成员 或填写其 OpenID。'
        if cmd.startswith('删除'):
            if roles.get(user) != cmd[2:]:
                return '该成员没有此角色。'
            del roles[user]
        else:
            roles[user] = cmd[2:]
        save(group,record,dict(record,roles=roles))
        return '已' + cmd + ' ' + user
    if group and not record.get('enabled'):
        return '本群查询已关闭。'
    if cmd == '服务器管理时长':
        if len(words)<2:
            return HELP
        words = [words[1], '时长'] + words[2:]
    action = words[1:] or ['在线']
    if action == ['ulx','showrounds']:
        action = ['回合']
    command = {'在线':'status','玩家':'players','回合':'round','时长':'rank'}.get(action[0])
    if not command or len(action)>2 or (len(action)==2 and (command=='round' or
            not re.fullmatch('[1-9][0-9]{0,2}',action[1]) or int(action[1])>365)):
        return HELP
    number = int(action[1]) if len(action)==2 else (7 if command=='rank' else 1)
    servers = request_api({'command':'servers'})['servers']
    if not servers:
        return '服主名下暂无可查询服务器。'
    if cmd == '服务器列表':
        return '服务器列表\n' + '\n'.join('%d服 · %s · %s' % (i,clean(s['name']),
            '在线' if s['online'] else '离线') for i,s in enumerate(servers,1))
    if not re.fullmatch('[1-9][0-9]{0,3}服',words[0]) or int(words[0][:-1])>len(servers):
        return '发送「服务器列表」查看当前编号。'
    server = servers[int(words[0][:-1])-1]
    data = request_api({'command':command,'server':server['id'],'days':number})
    title, rows = render(data, command, number)
    if group and get_config('cards',True) and card(group,title,rows):
        return ''
    return title + '\n' + '\n'.join(rows)


ROLE_COMMANDS = [action+r for r in ROLES for action in ('添加','删除')] + [r+'列表' for r in ROLES]
COMMANDS = ROLE_COMMANDS + ['授权群','指定群','撤销授权','查询所有群授权','群标识','我的标识',
    '授权系统','权限系统','权限列表','服务器帮助','查询授权','群管状态','我的身份','群管',
    '身份查询','查询身份','查看身份','成员信息','查管理','服务器列表','服务器管理时长']


def on_message(msg):
    group = str(msg.get('group_id') or '')
    sender = str(msg.get('sender_id') or '')
    words = (msg.get('content') or '').strip().lstrip('/').split()
    if not words or not valid(sender) or (group and not valid(group)):
        return True
    if words[0] not in COMMANDS and not re.fullmatch('[1-9][0-9]{0,3}服',words[0]):
        return True
    try:
        text = handle(msg,words,group,sender)
    except Exception:
        text = '操作未确认。请核对插件配置、授权和连接后重试。'
    if text:
        reply(text)
    return False
