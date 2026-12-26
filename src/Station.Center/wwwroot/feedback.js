// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
(() => {
    const node=(tag,cls,text='')=>{
        const el=document.createElement(tag);
        el.className=cls;
        el.textContent=text;
        return el;
    };
    let active=null,last=null;
    function remember(button){last=button;queueMicrotask(()=>{last=null;});}
    function toast(text){
        const parent=document.activeElement?.closest('dialog[open]')||document.body;
        parent.querySelector('.station-toast')?.remove();
        const item=node('div','station-toast');
        item.setAttribute('role','status');
        parent.append(item);
        item.textContent=text;
        setTimeout(()=>item.remove(),2800);
    }
    function decide(verb,description,kind='danger',source=last||document.activeElement){
        const inputMode=kind==='reason',copyMode=kind==='copy';
        const no=inputMode?null:false;
        if(active)return Promise.resolve(no);
        return new Promise(resolve=>{
            const owner=source?.closest('dialog[open]')||document.querySelector('dialog[open]:focus-within')||document.querySelector('dialog[open]');
            const rect=source?.getBoundingClientRect();
            const light=!owner&&kind==='near'&&source!==document.body&&rect?.width>0;
            const panel=node(owner?'section':'dialog','station-choice '+kind+(light?' anchored':''));
            const title=node('h2','choice-title',verb);
            const detail=node('p','choice-desc',copyMode?'浏览器未能自动复制，请选中下方链接复制。':description);
            panel.setAttribute('aria-labelledby','choice-title');
            panel.setAttribute('aria-describedby','choice-desc');
            title.id='choice-title';detail.id='choice-desc';
            const actions=node('div','choice-actions');
            const cancel=node('button','choice-cancel',copyMode?'关闭':kind==='discard'?'继续编辑':'取消');
            const accept=node('button','choice-go primary',verb);
            cancel.type=accept.type='button';
            cancel.autofocus=true;
            actions.append(cancel);
            if(!copyMode)actions.append(accept);
            panel.append(title,detail);
            let field;
            if(inputMode||copyMode){
                const label=node('label','choice-label',copyMode?'运维登录链接':'解封原因');
                field=node('textarea','choice-field');
                field.rows=3;field.setAttribute('aria-describedby','choice-desc');
                if(copyMode){field.value=description;field.readOnly=true;}
                else{field.required=true;accept.disabled=true;field.oninput=()=>accept.disabled=!field.value.trim();}
                label.append(field);panel.append(label);
            }
            panel.append(actions);
            const scroll=owner?.scrollTop;
            const previous=document.activeElement;
            const siblings=owner?Array.from(owner.children).filter(el=>!el.inert):[];
            const abort=new AbortController();
            const on=(el,event,fn)=>el.addEventListener(event,fn,{signal:abort.signal});
            const finish=result=>{
                if(active!==dismiss)return;
                active=null;abort.abort();
                if(owner){owner.classList.remove('station-reviewing');siblings.forEach(el=>el.inert=false);}
                else panel.close();
                panel.remove();
                if(owner)owner.scrollTop=scroll;
                const back=previous===document.body?source:previous;
                if(back?.isConnected)setTimeout(()=>{if(!active&&back.isConnected&&!back.disabled&&(document.activeElement===document.body||document.activeElement===owner))back.focus({preventScroll:true});},0);
                resolve(result);
            };
            const dismiss=()=>finish(no);
            active=dismiss;
            cancel.onclick=dismiss;
            accept.onclick=()=>finish(inputMode?field.value.trim():true);
            on(window,'popstate',dismiss);
            on(owner||panel,'cancel',event=>{event.preventDefault();dismiss();});
            if(owner){
                panel.setAttribute('role','group');
                siblings.forEach(el=>el.inert=true);
                owner.prepend(panel);owner.classList.add('station-reviewing');
                owner.scrollTop=0;
                on(owner,'close',dismiss);
            }else{
                document.body.append(panel);
                panel.showModal();
                if(light){
                    const position=()=>{
                        const box=source.getBoundingClientRect(),w=panel.offsetWidth,h=panel.offsetHeight;
                        const clamp=(v,max)=>Math.max(10,Math.min(max-10,v));
                        panel.style.left=clamp(box.right-w,innerWidth-w)+'px';
                        panel.style.top=clamp(box.bottom+8+h>innerHeight?box.top-h-8:box.bottom+8,innerHeight-h)+'px';
                    };
                    position();on(window,'resize',position);
                    on(panel,'click',e=>{
                        const b=panel.getBoundingClientRect();
                        if(e.target===panel&&(e.clientX<b.left||e.clientX>b.right||e.clientY<b.top||e.clientY>b.bottom))dismiss();
                    });
                }
            }
            (field||cancel).focus({preventScroll:true});
            if(copyMode)field.select();
        });
    }
    function protectDraft(dialog,close){
        let dirty=false;
        dialog.addEventListener('input',e=>{
            if(!e.target.closest('.station-choice')&&e.target.matches('textarea,input[type=file],input:not([type]),input[type=text],input[type=number]'))dirty=true;
        });
        const request=async()=>{
            if(dialog.querySelector('form button.primary:disabled, form>button.danger:disabled'))return;
            if(!dirty||await decide('放弃草稿','关闭后，已填写的内容和所选截图会一起清除。','discard',close))dialog.close();
        };
        close.onclick=request;
        dialog.addEventListener('cancel',event=>{event.preventDefault();if(!active)request();});
        dialog.addEventListener('close',()=>{dirty=false;});
        dialog.addEventListener('draftreset',()=>{dirty=false;});
        return request;
    }
    window.StationFeedback={remember,decide,toast,protectDraft,get pending(){return !!active;}};
})();
