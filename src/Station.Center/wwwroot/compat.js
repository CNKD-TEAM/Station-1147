// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
// Some embedded Android browsers support AbortController but not the signal factories.
(function(){
    'use strict';
    if(!Object.hasOwn)Object.hasOwn=function(o,k){return Object.prototype.hasOwnProperty.call(o,k);};
    if(!Array.prototype.at)Object.defineProperty(Array.prototype,'at',{configurable:true,writable:true,value:function(i){
        i=Math.trunc(i)||0;return this[i<0?this.length+i:i];
    }});
    if(window.crypto&&!crypto.randomUUID&&crypto.getRandomValues)crypto.randomUUID=function(){
        var a=crypto.getRandomValues(new Uint8Array(16));
        a[6]=(a[6]&15)|64;a[8]=(a[8]&63)|128;
        return Array.from(a,function(b,i){return ([4,6,8,10].includes(i)?'-':'')+('0'+b.toString(16)).slice(-2);}).join('');
    };
    if(!window.AbortController||!window.AbortSignal)return;
    if(typeof AbortSignal.timeout!=='function')AbortSignal.timeout=function(ms){
        var controller=new AbortController();
        setTimeout(function(){controller.abort(new DOMException('连接超时，请重试。','TimeoutError'));},ms);
        return controller.signal;
    };
    if(typeof AbortSignal.any!=='function')AbortSignal.any=function(signals){
        var controller=new AbortController();
        function stop(e){
            signals.forEach(function(s){s.removeEventListener('abort',stop);});
            controller.abort(e.target.reason);
        }
        for(var i=0;i<signals.length;i++){
            if(signals[i].aborted){stop({target:signals[i]});break;}
            signals[i].addEventListener('abort',stop);
        }
        return controller.signal;
    };
})();
