// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

// Generated from portal.js by native-model.mjs
final class PortalData {
    public static V permissions=new V().put("live.read","查看在线玩家").put("live.broadcast","文字广播").put("live.kick","移出玩家").put("live.teleport","传送玩家").put("penalty.read","查看本服处罚与玩家档案").put("warning.read","查看警告").put("warning.issue","下发警告").put("warning.revoke","撤销警告").put("ban.issue","执行本服封禁").put("ban.revoke","解除本服封禁").put("ban.sync","合作组联动（还需相应的封禁或解封权限）").put("audit.read","查看审计和游戏事件").put("audit.export","导出审计").put("rule.read","查看规则和处置回执").put("rule.edit","编辑警告规则").put("template.edit","编辑预设理由模板").put("appeal.submit","代玩家提交全局封禁申诉、查看本人提交结果").put("proposal.read","查看本人提案").put("proposal.submit","提交全局封禁提案").put("member.moderate","管理等级低于自己的成员（需同时拥有具体操作权）").put("member.override","无视原生管理员保护（仅授予高管，仍需对应操作权限）").put("native.panel","游戏管理面板（须同时设置游戏身份组）").put("native.reserved","游戏预留入服位").put("native.giveitem","游戏发放物品").put("native.forceclass","游戏更改角色").put("native.other","游戏其他原生操作");
    public static String[][] pages=new String[][]{
        new String[]{"总览","home","工作台","处理当前身份可访问的管理任务。","M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z"},
        new String[]{"总览","platform","平台总览","查看全站逻辑服、节点回执与待处理任务。","M3 20h18 M5 16V9 M12 16V4 M19 16v-5"},
        new String[]{"总览","alerts","运维告警","查看授权范围内的告警与确认记录。","M5 17h14l-2-4V9a5 5 0 0 0-10 0v4z M10 20h4"},
        new String[]{"服务器","fleet","服务器控制","","M3 4h18v6H3z M3 14h18v6H3z M6 7h1 M6 17h1"},
        new String[]{"服务器","processDesk","进程管理","","M2 12h5l3-8 4 16 3-8h5"},
        new String[]{"服务器","fileDesk","文件管理","","M3 5h7l2 3h9v12H3z"},
        new String[]{"服务器","servers","接入与下载","查看授权范围内的游戏服与节点连接。","M12 3v12m-5-5 5 5 5-5 M4 15v5h16v-5"},
        new String[]{"服务器","market","插件市场","管理游戏服扩展、客户端界面和管理组权限。","M4 4h6v6H4z M14 4h6v6h-6z M4 14h6v6H4z M17 14v6 M14 17h6"},
        new String[]{"服务器","developer","开发者中心","管理插件版本、审核进度和购买授权。","M8 6l-6 6 6 6m8-12 6 6-6 6M14 3l-4 18"},
        new String[]{"服务器","operations","规则与运维","警告规则、理由模板、合作关系和节点运维。","M3 7h5m4 0h9 M8 5h4v4H8z M3 17h10m4 0h4 M13 15h4v4h-4z"},
        new String[]{"服务器","branches","分服同步组","同一社区的多个逻辑服共享管理设置。每个服只能加入一个分服组。","M3 3h7v5H3z M14 16h7v5h-7z M3 16h7v5H3z M6 8v8m0-4h11v4"},
        new String[]{"服务器","titleList","称号管理","查看玩家的称号、来源和同步状态。可单独修改显示，保留原有权限。","M4 5h2 M10 5h10 M4 12h2 M10 12h10 M4 19h2 M10 19h10"},
        new String[]{"服务器","titles","身份与权限","配置玩家与身份组，管理称号样式和游戏权限。","M3 6l5 5 4-7 4 7 5-5-2 11H5z M6 20h12"},
        new String[]{"服务器","gameLogs","游戏日志","查看授权逻辑服的击杀、玩家进出与关键游戏状态。","M5 3h14v18H5z M8 8h8m-8 4h8m-8 4h5"},
        new String[]{"玩家","live","实时玩家","","M2 12h5l3-8 4 16 3-8h5"},
        new String[]{"玩家","directory","玩家目录","","M4 4h16v16H4z M9 9a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M7 17q5-7 10 0"},
        new String[]{"玩家","online","游戏指令","查看本服在线名单、当前位置和操作回执。","M3 4h18v16H3z M7 9l3 3-3 3m6 0h4"},
        new String[]{"玩家","tools","警告与处罚","选择逻辑服和已授权的管理工具。","M12 2l9 17H3z M12 9v4m0 3v.1"},
        new String[]{"玩家","playerHistory","处罚档案","查找有警告或封禁记录的玩家，离线时也可查看档案。","M3 6h7l2 2h9v12H3z M8 12h8m-8 4h5"},
        new String[]{"封禁与申诉","bans","封禁管理","按分服组或逻辑服查看处罚，提交全局封禁与申诉。","M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0 M6 6l12 12"},
        new String[]{"封禁与申诉","review","全局封禁审核","在中心查看提案、证据与审理状态。","M12 2l8 3v7q0 6-8 10-8-4-8-10V5z M8 12l3 3 5-6"},
        new String[]{"封禁与申诉","appeals","申诉工单","查看并处理中心权限范围内的申诉。","M3 4h18v13H9l-6 4z M7 9h10m-10 4h6"},
        new String[]{"封禁与申诉","banGroups","服务器组封禁","管理本服主范围内的组封禁与成员服。","M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0 M6 6l12 12"},
        new String[]{"平台管理","workspaces","服主空间","查看各服主的账号状态、成员数量和纳管逻辑服。","M4 21V3h11v18 M15 9h5v12H3 M8 8h3m-3 5h3"},
        new String[]{"平台管理","accounts","账号管理","查询全站管理账号，调整角色、登录状态和在线会话。","M8 8a4 4 0 1 0 8 0a4 4 0 1 0-8 0 M4 21q0-6 8-6t8 6"},
        new String[]{"平台管理","siteSettings","站点管理","配置站点资料、账号策略、邮件验证、全局治理和维护。","M12 2l9 5v10l-9 5-9-5V7z M9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0"},
        new String[]{"人员与安全","team","成员与权限组","给成员分配可管理的逻辑服和组内权限。","M5 8a4 4 0 1 0 8 0a4 4 0 1 0-8 0 M2 20q0-5 7-5t7 5 M16 5q6 3 0 7m2 3q4 1 4 5"},
        new String[]{"人员与安全","staffRank","管理在线时长","按游戏 UID 统计管理成员在本服的在线时间。","M3 20h18 M6 17v-6 M12 17V4 M18 17V8"},
        new String[]{"人员与安全","botKeys","群助手","复制 API 地址，管理服主的只读 Key。","M4 4h16v13H9l-5 4z M8 9h8m-8 4h5"},
        new String[]{"人员与安全","trace","审计追踪","","M3 11a8 8 0 1 0 16 0a8 8 0 1 0-16 0 M17 17l5 5m-14-11 2 2 4-4"},
        new String[]{"人员与安全","siteAudit","操作记录","按操作人、逻辑服、事件和时间检索审计记录。","M4 9a9 9 0 1 1 0 6 M4 4v5h5m3-2v6l3 2"},
        new String[]{"人员与安全","sessions","账号安全","查看和撤销自己的登录会话。","M5 10h14v11H5z M8 10V7a4 4 0 1 1 8 0v3m-4 4v3"}
    };
}
