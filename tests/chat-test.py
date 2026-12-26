# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
import copy
import json
import time
from pathlib import Path
root = Path(__file__).resolve().parents[1] / 'src/Station.Chat'
settings = json.loads((root/'plugin.json').read_text(encoding='utf-8-sig'))['settings']
assert [s['key'] for s in settings] == ['endpoint','api_key','cards']
db, calls, messages = {}, [], []
def store(k,v):
    db[k] = copy.deepcopy(v)
    return dict(success=True)
def cas(k,version,v):
    assert version == db[k]['_version']
    return store(k,v)
def first(k,v):
    assert k not in db
    return store(k,v)
def is_owner(u):
    return u == 'boss'
def storage_get_fresh(k,d):
    return copy.deepcopy(db.get(k,d))
storage_compare_and_set,storage_set_if_absent=cas,first
storage_keys=lambda p:list(db)
reply=messages.append
secret='owner_'+'A'*64
get_config=lambda k,d:{'api_key':secret,'cards':False}.get(k,d)
class http:
    @staticmethod
    def post(url,json_data,headers,timeout):
        assert url == ENDPOINT and headers == {'Authorization':'Bearer '+secret}
        assert set(json_data)<= {'command','server','days'}
        calls.append(json_data)
        data={'servers':[dict(id='one',name='1',online=False),dict(id='two',name='2',online=True)]}
        if json_data['command']!='servers':
            assert json_data['server']=='two'
            data=dict(name='2',online=True,count=1,players=[dict(nickname='Test')],round='started',rows=[dict(seconds=10801,label='Test')],days=json_data['days'])
        return dict(success=True,data=data)
exec(compile((root/'main.py').read_text(encoding='utf-8-sig'),'main.py','exec'))
def run(text,who='boss',group='main',raw=None):
    n=len(messages)
    assert on_message(dict(group_id=group,sender_id=who,content=text,raw_data=raw)) is False
    assert len(messages)==n+1 and secret not in messages[-1],text
    assert '未确认' not in messages[-1],text
    return messages[-1]
assert '仅机器人主人' in run('授权群 永久','user')
assert '未授权' in run('1服','user') and not calls
assert '30 天' in run('授权群 30 备注')
assert '备注' in run('查询授权','user')
assert '90 天' in run('授权群 90天')
assert '永久' in run('授权群 永久')
for name in ('副主','群主','管理'):
    assert '仅主人' in run('添加'+name+' user','user')
    assert '已添加' in run('添加'+name+' <@!user>')
    assert name in run('我的身份','user')
    assert name in run('身份查询','boss',raw={'referenced_message':{'author':{'member_openid':'user'}}})
    assert 'user' in run(name+'列表')
    assert '已删除' in run('删除'+name+' user')
assert '开启' in run('群管状态','user')
assert '已关闭' in run('群管 关闭')
assert '关闭' in run('2服','user') and not calls
run('群管 开启')
assert '2服' in run('服务器列表','user')
assert 'Test' in run('2服 玩家','user')
assert '进行中' in run('2服 回合','user')
assert '3小时' in run('服务器管理时长 2服 7','user')
assert '授权成功' in run('指定群 other 30天',group='')
assert 'other' in run('查询所有群授权',group='')
db[PREFIX+'other']['until']=int(time.time())-1
n=len(calls)
assert '到期' in run('2服','user','other')
assert '已撤销' in run('撤销授权')
assert '未授权' in run('2服','user')
assert len(calls)==n and on_message(dict(sender_id='a',content='hello')) is True
print('PASS chat v2 role isolation, local grants, expiry, revocation, private listing, multi-server API, no QQ identifiers')
