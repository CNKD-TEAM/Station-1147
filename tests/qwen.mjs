// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
import {randomUUID} from 'node:crypto';
import http from 'node:http';
import assert from 'node:assert/strict';
import {once} from 'node:events';
import {setTimeout as wait} from 'node:timers/promises';

export async function verify({owner,admin,anonymous,expect}){
    const p='/workspace/admin/',key='sk-test-a.b.c.'+randomUUID(), serverId=randomUUID();
    const headers=[], requests=[];
    const mock=http.createServer(async(req,res)=>{
        let data='';for await(const part of req)data+=part;
        headers.push(req.headers.authorization);
        const body=JSON.parse(data);requests.push(body);
        assert.equal(body.model,'qwen-mt-flash');
        if(req.headers.authorization!=='Bearer '+key)return res.writeHead(401).end('private error');
        const text=body.messages[0].content;
        if(text==='限流')return res.writeHead(429).end();
        if(text==='无效')return res.end('{}');
        res.setHeader('Content-Type','application/json');
        res.end(JSON.stringify({choices:[{message:{content:text==='こんにちは'?'Bonjour':'Hello'},finish_reason:'stop'}]}));
    });
    mock.listen(Number(process.env.STATION_QWEN_MOCK_PORT),'127.0.0.1');await once(mock,'listening');
    try{
        const cfg=p+'translation-settings', languages=p+'languages', t=p+'translate';
        const data={text:'こんにちは',source:'ja',target:'fr'};
        await expect(anonymous,languages,undefined,401);
        const before=await expect(owner,languages,undefined,200);
        assert.equal(Object.keys(before.languages).length,92);
        assert.equal(before.configured,false);
        await expect(owner,t,data,503);
        await expect(owner,cfg,{key},403);
        await expect(admin,cfg,{key:'wrong-kind'},400);
        await expect(admin,cfg,{key,workspace:'unsafe.invalid'},400);
        assert.equal(requests.length,0);
        await expect(owner,p+'server',{serverId,name:'测试服',game:'classified'},201);
        const route='/api/servers/'+serverId+'/';
        await expect(owner,route+'translation',{enabled:true},200);
        const history=()=>expect(owner,route+'penalties',undefined,200);
        for(const [player,original] of [['58774','禁止刷屏'],['88720','test']])
            await expect(owner,route+'penalties',{requestId:randomUUID(),kind:'warning',original,player},200);
        const ban=await expect(owner,route+'penalties',{requestId:randomUUID(),kind:'ban',original:'封禁测试',player:'99871'},200);
        await expect(owner,route+'revoke',{penaltyId:ban.id},200);
        const expired=await expect(owner,route+'penalties',{requestId:randomUUID(),kind:'warning',original:'过期警告',player:'99872',duration:'1s'},200);
        const settle=async()=>{
            for(let i=0;i<32;i++){
                const rows=await history();
                if(!rows.some(r=>r.translation_status==='pending'))return rows;
                await wait(250);
            }
            throw Error('worker timeout');
        };
        const rows=await settle();
        await wait(1050);
        assert.equal(rows.find(r=>r.original==='test').translation_status,'off');
        assert.equal(rows.find(r=>r.original==='禁止刷屏').translation_status,'failed');
        await expect(admin,cfg,{key},200);
        await expect(admin,cfg,{key:key+'bad'},502);
        const saved=await expect(admin,languages,undefined,200);
        assert.equal(saved.configured,true);assert.ok(!JSON.stringify(saved).includes(key));
        assert.equal((await expect(owner,t,data,200)).translatedText,'Bonjour');
        assert.deepEqual(requests.at(-1).translation_options,{source_lang:'ja',target_lang:'fr'});
        await expect(owner,t,{...data,source:'auto',target:'zh_tw'},200);
        await expect(owner,t,{...data,target:'ja'},400);
        await expect(owner,t,{...data,text:'限流'},429);
        await expect(owner,t,{...data,text:'无效'},502);
        await expect(owner,p+'translation-retry/'+randomUUID(),{},403);
        const retry=p+'translation-retry/'+serverId;
        await expect(admin,retry,{},403);
        await expect(owner,retry+'?penaltyId=bad',{},400);
        await expect(owner,route+'translation',{enabled:false},200);
        await expect(owner,retry,{},409);
        await expect(owner,route+'translation',{enabled:true},200);
        assert.equal((await expect(owner,retry+'?penaltyId='+randomUUID(),{},200)).queued,0);
        assert.equal((await expect(owner,retry+'?penaltyId='+ban.id,{},200)).queued,1);
        assert.equal((await expect(owner,retry+'?penaltyId='+ban.id,{},200)).queued,0);
        assert.equal((await expect(owner,retry,{},200)).queued,2);
        const after=await settle();
        assert.equal(after.length,4);
        for(const id of [ban.id,expired.id]){
            const before=rows.find(r=>r.id===id),updated=after.find(r=>r.id===id);
            assert.equal(updated.english,'Hello');
            assert.ok(updated.revoked||Date.parse(updated.expires)<Date.now());
            assert.deepEqual(updated,{...before,translation_status:'done',english:'Hello'});
        }
        const translated=after.find(r=>r.original==='禁止刷屏');
        assert.equal(translated.id,rows.find(r=>r.original==='禁止刷屏').id);
        assert.equal(translated.english,'Hello');
        assert.equal((await expect(owner,p+'translation-retry/'+serverId,{},200)).queued,0);
        assert.ok(!JSON.stringify(requests).includes('58774'));
        console.log('PASS: Qwen configuration, failure isolation, automatic translation, manual language pairs, permissions, retry and English skip');
    }finally{mock.close();}
}
