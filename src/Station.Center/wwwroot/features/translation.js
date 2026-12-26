// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
(()=>{
    const $=name=>document.getElementById('mt'+name);
    const dialog=$('Dialog'), from=$('From'), to=$('To'), input=$('Text'), result=$('Output');
    const notice=text=>{$('Notice').textContent=text;};
    const path='/workspace/admin/';
    let controller,active=false;
    const reset=()=>{
        $('Result').hidden=true;
        result.textContent='';
        $('Swap').disabled=from.value==='auto';
        notice('');
    };
    const status=(ready,count)=>{
        $('Status').textContent=ready?'阿里云 Qwen-MT · '+count+' 种语言互译':'尚未配置百炼翻译，需由中心平台管理员启用。';
        $('Run').disabled=$('Queue').disabled=!ready;
    };
    async function open(settings=false,serverId=null){
        controller?.abort();
        controller=new AbortController();
        const signal=controller.signal;
        $('Status').textContent='正在读取语言列表…';
        $('Admin').hidden=$('Retry').hidden=$('Translate').hidden=true;
        $('Config').reset();
        $('Translate').reset();
        reset();
        dialog.showModal();
        try{
            const data=await api(path+'languages',undefined,signal);
            if(signal.aborted)return;
            const list=Object.entries(data.languages);
            status(data.configured,list.length);
            $('Admin').hidden=!data.admin;
            $('Admin').open=data.admin&&(settings||!data.configured);
            $('Config').hidden=!data.editable;
            $('Managed').hidden=data.editable;
            $('Workspace').value=data.workspace||'';
            from.replaceChildren(new Option('自动识别','auto'));
            to.replaceChildren();
            for(const [code,name] of list){
                from.add(new Option(name,code)); to.add(new Option(name,code));
            }
            from.value='auto';to.value='en';reset();
            $('Translate').hidden=false;
            const servers=state.view?.workspace?.owns?state.view.servers:[];
            $('Server').replaceChildren(...servers.map(s=>new Option(s.name,s.id)));
            $('Retry').hidden=!servers.length;
            $('Retry').open=!!serverId;
            if(serverId)$('Server').value=serverId;
            if(serverId)$('Retry').scrollIntoView({block:'nearest'});
        }catch(error){if(!signal.aborted)$('Status').textContent=error.message;}
    }
    async function run(button,url,data,done){
        if(active)return;
        const signal=controller.signal;
        active=true;
        const previous=button.textContent;
        button.disabled=true;button.textContent='处理中…';
        notice('');
        try{
            const reply=await api(path+url,data,signal);
            if(!signal.aborted)done(reply);
        }catch(error){if(!signal.aborted)notice(error.message);}
        finally{
            button.disabled=false;button.textContent=previous;active=false;
        }
    }
    $('Open').onclick=()=>open();
    $('Settings').onclick=()=>open(true);
    document.addEventListener('station:translate',e=>open(false,e.detail));
    $('Close').onclick=()=>dialog.close();
    new MutationObserver(()=>{
        if(dialog.open)return;
        controller.abort();
        $('Config').reset();input.value='';reset();
        $('Server').replaceChildren();
    }).observe(dialog,{attributes:true,attributeFilter:['open']});
    new MutationObserver(()=>{if(el('console').hidden&&dialog.open)dialog.close();})
        .observe(el('console'),{attributes:true,attributeFilter:['hidden']});
    from.onchange=to.onchange=input.oninput=reset;
    $('Swap').onclick=()=>{
        if(from.value==='auto')return;
        [from.value,to.value]=[to.value,from.value];
        if(result.textContent)input.value=result.textContent;
        reset();
    };
    $('Config').onsubmit=e=>{
        e.preventDefault();
        const key=$('Key').value.trim();
        $('Key').value='';
        if(!/^sk-[a-zA-Z0-9_.-]{12,250}$/.test(key))return notice('请输入百炼 API Key，请勿填写云账号 AccessKey。');
        run($('Save'),'translation-settings',{key,workspace:$('Workspace').value.trim()},data=>{
            status(true,to.options.length);
            notice('已保存。试译结果为「'+data.translatedText+'」');
            $('Admin').open=false;
        });
    };
    $('Translate').onsubmit=e=>{
        e.preventDefault();reset();
        const text=input.value.trim(),source=from.value,target=to.value;
        if(!text)return notice('请先输入文字。');
        if(source===target)return notice('请选择不同的原文和译文语言。');
        run($('Run'),'translate',{text,source,target},data=>{
            if(text!==input.value.trim()||source!==from.value||target!==to.value)return;
            result.textContent=data.translatedText;
            $('Result').hidden=false;
            result.scrollIntoView({block:'nearest'});
        });
    };
    $('Copy').onclick=async()=>{
        try{await navigator.clipboard.writeText(result.textContent);notice('译文已复制');}
        catch{notice('请选中译文后手动复制。');}
    };
    $('Queue').onclick=()=>{
        const server=$('Server').value;
        if(!server)return notice('请先选择逻辑服。');
        run($('Queue'),'translation-retry/'+encodeURIComponent(server),{},data=>{
            notice(data.queued?'已提交 '+data.queued+' 条记录，稍后可在处罚记录查看译文。':'没有可补译的记录，请确认本服已开启自动翻译。');
            if(data.queued)document.dispatchEvent(new CustomEvent('station:translation-retry',{detail:server}));
            $('Notice').scrollIntoView({block:'nearest'});
        });
    };
})();
