// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
'use strict';
(() => {
  const previews = {
    fleet: ['服务器控制台演示','切换逻辑服，查看回合状态、在线人数和插件版本。'],
    live: ['实时玩家列表示例','按服名、房间或角色查找在线玩家，用 UID 区分同名玩家。'],
    bans: ['封禁管理示例','按分服组或逻辑服核对处罚范围、处理人和有效期。']
  };
  const choices = document.querySelectorAll('[data-feature]');
  const screen = document.getElementById('screen');
  for (const choice of choices) {
    choice.onclick = () => {
      const name = choice.dataset.feature;
      for (const b of choices) b.setAttribute('aria-pressed',String(b === choice));
      const [alt,description] = previews[name];
      document.getElementById('caption').textContent = description;
      screen.alt = alt;
      document.getElementById('screenLink').href = screen.src = '/preview/'+name+'.png';
    };
  }
})();
