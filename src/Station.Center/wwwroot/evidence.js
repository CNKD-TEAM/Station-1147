// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
function fileContent(file,limit){
    if(!file||file.size<1||file.size>limit)throw Error('请选择符合大小限制的文件');
    return new Promise((resolve,reject)=>{
        const reader=new FileReader();
        reader.onload=()=>resolve(String(reader.result).split(',',2)[1]);
        reader.onerror=()=>reject(Error('读取文件失败'));
        reader.readAsDataURL(file);
    });
}
const evidenceSelections=new WeakMap();
function evidenceField(){
    return ['file','证据截图','file',{accept:'image/png,image/jpeg',multiple:true}];
}
function evidenceButton(label,fn,style){
    const button=textNode('button',label,style);
    button.type='button';
    button.onclick=fn;
    return button;
}
function previewEvidence(items,index){
    const dialog=document.createElement('dialog');
    dialog.className='evidence-viewer';
    dialog.setAttribute('aria-label','证据截图预览');
    const image=new Image(),stage=textNode('div','','evidence-stage');
    const name=textNode('strong',''),counter=textNode('span','');
    counter.setAttribute('aria-live','polite');
    const prev=evidenceButton('上一张',()=>show(index-1));
    const next=evidenceButton('下一张',()=>show(index+1));
    const close=evidenceButton('关闭',()=>dialog.close());
    const zoom=evidenceButton('原图',()=>resize(!stage.classList.contains('original')));
    function resize(original){
        stage.classList.toggle('original',original);
        zoom.textContent=original?'适应窗口':'原图';
        stage.scrollTo(0,0);
    }
    function show(i){
        if(i<0||i>=items.length)return;
        index=i;
        const item=items[i];
        image.src=item.src;
        image.alt=name.textContent=item.name;
        counter.textContent=(i+1)+' / '+items.length;
        prev.disabled=i===0;
        next.disabled=i===items.length-1;
        resize(false);
    }
    image.onclick=zoom.onclick;
    stage.append(image);
    const head=document.createElement('header'),nav=document.createElement('nav');
    head.append(name,zoom,close);
    nav.append(prev,counter,next);
    nav.hidden=items.length<2;
    dialog.append(head,stage,nav);
    dialog.onkeydown=event=>{
        if(event.key==='ArrowLeft'||event.key==='ArrowRight'){
            event.preventDefault();
            show(index+(event.key==='ArrowLeft'?-1:1));
        }
    };
    dialog.onclick=event=>{if(event.target===dialog)dialog.close();};
    dialog.onclose=()=>dialog.remove();
    document.body.append(dialog);
    show(index);
    dialog.showModal();
    close.focus();
    return dialog;
}
function setupEvidenceFiles(input){
    const form=input.form||input.closest('section');
    form.classList.add('evidence-form');
    const section=textNode('div','','evidence-block');
    const bar=textNode('div','','evidence-bar');
    const count=textNode('strong',''),hint=textNode('small','PNG 或 JPG，每张最多 2 MiB。点击缩略图可放大。');
    const add=evidenceButton('＋ 添加截图',()=>input.click());
    const message=textNode('span','','evidence-message');
    message.setAttribute('role','status');
    const list=textNode('div','','evidence-grid');
    bar.append(count,add,hint);
    input.parentElement.replaceWith(section);
    input.hidden=true;
    const undo=textNode('div','','evidence-undo');
    undo.setAttribute('role','status');
    section.append(input,bar,message,undo,list);
    const selection={items:[],busy:false};
    evidenceSelections.set(input,selection);
    const items=selection.items;
    function update(){
        count.textContent='证据截图　'+items.length+' / 10';
        for(const button of list.querySelectorAll('.evidence-remove'))button.disabled=selection.busy;
        add.disabled=items.length>=10||selection.busy;
        add.textContent=items.length>=10?'已选满':selection.busy?'读取中…':'＋ 添加截图';
        list.hidden=!items.length;
    }
    function append(item){
        const card=textNode('div','','evidence-item');
        const view=evidenceButton('',()=>previewEvidence(items,items.indexOf(item)),'evidence-open');
        view.title='预览 '+item.name;
        view.setAttribute('aria-label',view.title);
        const caption=textNode('span',item.name);
        const image=new Image();
        image.alt='';
        image.src=item.src;
        view.append(image,caption);
        const remove=evidenceButton('×',()=>{
            
            if(selection.busy)return;
            const index=items.indexOf(item);
            if(index<0)return;
            items.splice(index,1);
            const restore=evidenceButton('撤销',()=>{
                if(selection.busy||items.length>=10||items.includes(item))return;
                items.splice(index,0,item);
                list.insertBefore(card,list.children[index]||null);
                undo.replaceChildren();
                update();
                input.dispatchEvent(new Event('input',{bubbles:true}));
                view.focus();
            });
            undo.replaceChildren(textNode('span','已移除 1 张截图'),restore);
            card.remove();
            message.textContent='';
            update();
            input.dispatchEvent(new Event('input',{bubbles:true}));
            add.focus();
        },'evidence-remove');
        remove.setAttribute('aria-label','移除 '+item.name);
        remove.title='移除此图';
        card.append(view,remove);
        list.append(card);
    }
    input.onchange=async()=>{
        const batch=Array.from(input.files);
        input.value='';
        if(selection.busy||!batch.length)return;
        selection.busy=true;
        undo.replaceChildren();
        update();
        const notices=new Set();
        for(const file of batch){
            if(items.length>=10){notices.add('最多保留 10 张，超出的图片未添加。');break;}
            if(!file.size||file.size>2097152||!['image/png','image/jpeg'].includes(file.type)){
                notices.add(file.name+(!file.size?' 是空文件。':file.size>2097152?' 超过 2 MiB。':' 仅支持 PNG 和 JPG。'));
                continue;
            }
            try{
                const content=await fileContent(file,2097152);
                if(items.some(item=>item.content===content)){notices.add(file.name+' 已添加，跳过重复图片。');continue;}
                const src='data:'+file.type+';base64,'+content;
                const image=new Image();
                image.src=src;
                await image.decode();
                if(image.naturalWidth>8192||image.naturalHeight>8192||image.naturalWidth*image.naturalHeight>8000000){
                    notices.add(file.name+' 超过 800 万像素或单边 8192 像素。');
                    continue;
                }
                const item={name:file.name,content,src};
                items.push(item);
                append(item);
            }catch{notices.add(file.name+' 无法读取。');}
        }
        selection.busy=false;
        message.textContent=[...notices].join(' ');
        update();
        input.dispatchEvent(new Event('input',{bubbles:true}));
    };
    update();
}
function readScreenshots(input){
    const {busy,items}=evidenceSelections.get(input);
    if(busy)throw Error('正在读取截图，请稍后提交');
    if(!items.length)throw Error('请至少添加一张证据截图');
    return items.map(item=>item.content);
}
