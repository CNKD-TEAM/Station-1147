// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';

function playerUid(identity){
    return (identity||'').replace(/^([1-9][0-9]{0,18})@classified$/,'$1');
}

// Only the UID or session is submitted. The display label is always rendered as text.
function playerLabel(identity,nickname){
    const uid=playerUid(identity);
    if(!/^[1-9][0-9]{0,18}$/.test(uid))return uid;
    const name=(nickname||'').trim();
    return name&&name!==uid?name+'（UID '+uid+'）':'UID '+uid;
}

function labelPlayerInput(input,game){
    const classified=game==='classified';
    input.labels[0].firstChild.textContent=classified?'玩家 UID':game?'游戏账号':'玩家 UID 或游戏账号';
    input.placeholder=classified?'例如 1147':game?'输入游戏账号':'Classified Site 请填写数字 UID';
    input.inputMode=classified?'numeric':'text';
}
