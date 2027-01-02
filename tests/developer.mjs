// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
import assert from 'node:assert/strict';
import {generateKeyPairSync,sign,verify} from 'node:crypto';
import {readFile} from 'node:fs/promises';
import {join} from 'node:path';

export async function testDeveloper({owner,other,member,admin,server,group,base,expect}){
 const path='/workspace/admin/developer', market='/workspace/admin/market';
 const call=(who,body,status=200)=>expect(who,path,body,status);
 const dash=()=>call(admin), submit=(action,more={})=>call(admin,{action,...more});
 const file=async name=>(await readFile(join(process.env.STATION_SAMPLE_PATH,name))).toString('base64');
 await call(member,undefined,403);
 await call(owner,{action:'settings'},403);
 const archive=await file('roles.zip'),binary=await file('compiled/Station.Addon.roles.dll');
 const product={action:'submit',plugin:'roles',name:'示例角色',description:'被动生效',version:'1.0.0',file:archive,noPage:true,cents:0};
 await call(owner,product,403);
 await call(owner,{action:'apply',name:'演示创作者',summary:'角色与称号'});
 const dev=(await dash()).devs.find(d=>d.display_name==='演示创作者');
 await submit('reviewDeveloper',{id:dev.account_id,approve:true});
 await call(owner,{...product,noPage:false},400);
 await call(owner,{...product,validate:true});
 assert.equal((await dash()).submissions.length,0);
 const {id}=await call(owner,product);
 await call(other,{action:'source',id},404);
 assert.equal(Buffer.from(await submit('source',{id})).toString('base64'),archive);
 await call(owner,{action:'review',id,approve:true,file:binary},403);
 await call(admin,{action:'review',id,approve:true,file:archive},400);
 await submit('review',{id,approve:true,file:binary});
 const listing={action:'listing',plugin:'roles',revision:1,cents:0,position:1,recommended:true,published:true};
 await call(admin,listing);
 await call(admin,listing,409);
 const offer=(await expect(owner,market,undefined,200)).offers[0];
 assert.equal(offer.plugin,'roles');assert.equal(offer.management,false);
 const zip=Buffer.from(await call(owner,{action:'package',server,plugin:'roles'}));
 assert.ok(zip.includes(Buffer.from('Plugins/Station.Addon.roles.dll')));
 assert.ok(!zip.includes(Buffer.from('Role.cs'))&&!zip.includes(Buffer.from('plugin.json')));
 await call(owner,{action:'page',server,plugin:'roles',platform:'web'},404);

 const ui=await call(owner,{...product,version:'1.0.1',noPage:false,file:await file('ui.zip')});
 await submit('review',{id:ui.id,approve:true,file:await file('next/Station.Addon.roles.dll')});
 const grants={action:'permissions',server,plugin:'roles',group};
 await call(owner,{...grants,permissions:['view']});
 const pages=async()=>(await expect(member,market,undefined,200)).pages;
 assert.equal((await pages())[0].pages.android.blocks.length,1);
 await call(owner,{...grants,permissions:['view','extra']});
 assert.equal((await pages())[0].pages.windows.blocks.length,2);
 await call(owner,{...grants,permissions:[]});
 assert.equal((await pages()).length,0);
 const gen=()=>generateKeyPairSync('rsa',{modulusLength:2048});
 const merchant=gen(),gateway=gen();
 const setup={action:'settings',revision:1,enabled:true,method:'alipay,wxpay',merchant:'45678',
    privateKey:merchant.privateKey.export({type:'pkcs8',format:'der'}).toString('base64'),
    platformKey:gateway.publicKey.export({type:'spki',format:'der'}).toString('base64')};
 await call(admin,setup);
 await call(admin,{...setup,revision:2,privateKey:'',platformKey:''});
 assert.equal((await dash()).pay.enabled,true);
 assert.ok(!JSON.stringify(await dash()).includes(setup.privateKey));
 assert.equal((await call(owner)).pay,null);
 const price={...listing,plugin:'voice',cents:1234,license:'server',recommended:false};
 await call(admin,price);
 const download={action:'download',plugin:'voice',server};
 await expect(owner,market,download,403);
 const order={action:'order',server,plugin:'voice',revision:2,method:'alipay',cents:1};
 const bill=await call(owner,order);
 await call(owner,order,409);
 const checkout=await call(owner,{action:'checkout',id:bill.id});
 const canonical=fields=>Buffer.from(Object.keys(fields).sort().filter(k=>fields[k]!==''&&!['sign','sign_type'].includes(k)).map(k=>k+'='+fields[k]).join('&'));
 assert.equal(checkout.fields.money,'12.34');
 assert.ok(verify('sha256',canonical(checkout.fields),merchant.publicKey,Buffer.from(checkout.fields.sign,'base64')));
 const notify=async(extra={},key=gateway.privateKey)=>{
    const f={out_trade_no:checkout.fields.out_trade_no,pid:setup.merchant,trade_no:'SAMPLE001',type:'alipay',trade_status:'TRADE_SUCCESS',timestamp:checkout.fields.timestamp,money:'12.34',sign_type:'RSA',future:'扩展参数',...extra};
    f.sign=sign('sha256',canonical(f),key).toString('base64');
    return fetch(base+'/market/pay/notify?'+new URLSearchParams(f));
 };
 await call(admin,{action:'activate',id:bill.id},409);
 assert.equal((await notify({money:'0.01'})).status,409);
 assert.equal((await notify({},merchant.privateKey)).status,400);
 assert.equal((await notify({timestamp:'1000000000'})).status,400);
 assert.equal(await (await notify()).text(),'success');
 assert.equal(await (await notify()).text(),'success');
 assert.equal((await dash()).orders[0].status,'paid');
 await expect(owner,market,download,403);
 await submit('activate',bill);
 assert.equal(await (await notify()).text(),'success');
 await expect(owner,market,download,200);
 await submit('revoke',{...bill,note:'回归测试'});
 await expect(owner,market,download,403);
 await call(admin,{...price,revision:2,cents:0});
 await call(admin,{...setup,enabled:false,revision:3,privateKey:'',platformKey:''});
 console.log('PASS: developer, private sources, no UI, recommendation, signed V2, amount, idempotence, manual activation, revocation.');
}
