// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
async function init(){
    try{await refreshSiteProfile();}
    catch(error){set('authStatus',error.message);window.StationAppeal?.unavailable();}
    const code=params.get('owner')||params.get('aux');
    const role=code?'member':params.get('login')||'owner';
    const fragment=new URLSearchParams(location.hash.slice(1));
    const recovery=fragment.get('recover');
    if(recovery&&/^[0-9a-f]{64}$/i.test(recovery)){
        history.replaceState(null,'',location.pathname+location.search);
        startAuth(role);
        recoveryToken=recovery;
        el('email').value=fragment.get('email')||'';
        setSignup(false,true);
        return;
    }
    if(code){el('entryCode').value=code;startAuth(role);return;}
    try { await reload(); }
    catch(error) {
        startAuth(role);
        if(error.status!==401)set('authStatus',error.message);
        return;
    }
    await loadScreen().catch(error=>set('status',error.message));
}
init();
