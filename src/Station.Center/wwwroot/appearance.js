// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
// Blocking head script. Pick the palette before the first stylesheet or application frame.
(function(){
    const root=document.documentElement;
    function apply(theme){
        const night=theme==='night';
        root.dataset.theme=night?'night':'day';
        root.style.colorScheme=night?'dark':'light';
        root.style.setProperty('--boot-bg',night?'#101011':'#f5f5f7');
        root.style.setProperty('--boot-ink',night?'#f5f5f7':'#1d1d1f');
        root.style.backgroundColor='var(--boot-bg)';
        window.dispatchEvent(new Event('station-theme'));
    }
    window.stationAppearance=apply;
    let theme;
    try{theme=localStorage.getItem('station.appearance');}catch{}
    const preferred=()=>window.matchMedia&&matchMedia('(prefers-color-scheme: dark)').matches?'night':'day';
    apply(theme||preferred());
    window.addEventListener('storage',e=>{if(e.key==='station.appearance')apply(e.newValue||preferred());});
})();
