// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
window.StationDuration=(()=>{
    const units={d:86400,h:3600,m:60,s:1};
    const note='d 天 · h 小时 · m 分钟 · s 秒。1d30h = 54 小时，纯数字按分钟。永久请填“永久”。';
    function normalize(text){
        return text.trim().toLowerCase().replace(/分钟|分|min/g,'m').replace(/小时|时/g,'h').replace(/天/g,'d').replace(/秒/g,'s').replace(/([dhms])\s+(?=\d)/g,'$1');
    }
    function parse(text){
        const raw=normalize(text);
        if(raw==='永久')return null;
        if(!raw||raw.length>64||!/^(\d+|(?:\d+[dhms])+)$/.test(raw))throw Error('请填写时长，例如 1h30m 或永久');
        let total=0;
        for(const [,n,u] of raw.matchAll(/(\d+)([dhms]?)/g))total+=Number(n)*units[u||'m'];
        if(!Number.isSafeInteger(total)||total<=0||total>2147483647)throw Error('请填写有效的正数时长');
        return total;
    }
    function format(n){
        let out='';
        for(const [unit,size] of Object.entries(units)){
            if(n>=size)out+=Math.floor(n/size)+unit;
            n%=size;
        }
        return out;
    }
    function bounds(template){
        if(template?.min_seconds&&template?.max_seconds)return [template.min_seconds,template.max_seconds];
        const legacy=template?.tag?.match(/[（(]\s*(\d+(?:min|[dhms]|小时|分钟|天|秒))(?:\s*[-~至–]\s*(\d+(?:min|[dhms]|小时|分钟|天|秒)))?\s*[)）]/i);
        if(legacy)try{
            const low=parse(legacy[1]),high=parse(legacy[2]||legacy[1]);
            if(high>=low)return [low,high];
        }catch{}
        return null;
    }
    function mount(host){
        host.classList.add('station-duration');
        host.innerHTML='<label>时长<input type="text" maxlength="64" required autocomplete="off" placeholder="例如 30m 或 1d30h" aria-describedby="durationHelp-'+host.id+'"></label>'+
            '<small id="durationHelp-'+host.id+'"></small><div class="duration-picks"></div><small class="suggest"></small>'+
            '<button type="button" class="single-suggestion" hidden></button><input type="range" aria-label="在建议时长内调节" hidden><output aria-live="polite"></output>';
        const input=host.querySelector('input'),bar=host.querySelector('[type=range]'),hint=host.querySelector('.suggest');
        const picks=host.querySelector('.duration-picks'),preview=host.querySelector('output');
        const single=host.querySelector('.single-suggestion');
        host.querySelector('small').textContent=note;
        let range=null;
        function refresh(){
            input.setCustomValidity('');
            preview.textContent='';
            if(!input.value)return;
            try{
                const n=parse(input.value);
                if(n===null){preview.textContent='永久有效，不自动到期';return;}
                const hours=Math.floor(n/3600),minutes=Math.floor(n%3600/60),seconds=n%60;
                const label=(hours?hours+' 小时 ':'')+(minutes?minutes+' 分钟 ':'')+(seconds?seconds+' 秒 ':'');
                if(range)bar.value=String(n);
                preview.textContent=label+' · 预计到期 '+new Date(Date.now()+n*1000).toLocaleString('zh-CN',{hour12:false})+
                    (range&&(n<range[0]||n>range[1])?'（超出建议，仍可提交）':'');
            }catch(e){preview.textContent=e.message;input.setCustomValidity(e.message);}
        }
        input.oninput=refresh;
        const fill=value=>{input.value=value;refresh();};
        bar.oninput=()=>fill(format(+bar.value));
        function preset(template){
            range=bounds(template);
            hint.textContent=range?'建议 '+format(range[0])+(range[0]===range[1]?'':' – '+format(range[1]))+'，可自由填写':'';
            bar.hidden=!range||range[0]===range[1];
            single.hidden=!range||range[0]!==range[1];
            if(!single.hidden){
                single.textContent='填入建议时长 '+format(range[0]);
                single.onclick=()=>fill(format(range[0]));
            }
            if(range){bar.min=range[0];bar.max=range[1];bar.step=range.every(v=>v%60===0)&&range[1]-range[0]>=600?60:1;bar.value=range[0];}
            refresh();
        }
        function shortcuts(values){
            picks.replaceChildren();
            for(const value of values||[]){
                const button=document.createElement('button');
                button.type='button';button.textContent=value;button.onclick=()=>fill(value);picks.append(button);
            }
        }
        return {preset,shortcuts,reset(){fill('');preset(null);shortcuts([]);},
            read(){parse(input.value);return normalize(input.value);}};
    }
    return {parse,normalize,bounds,format,mount};
})();
