<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: Apache-2.0 -->
# Station 1147 · 游戏服务器管理中心

**署名团队 · CNKD**　　**制作人员 · Cola**

Station 1147 面向同时运营多个游戏服的社区。服主可以在一个工作台查看各服状态、分配管理权限，值班成员可以按 UID 查找玩家、核对历史记录。跨服封禁和申诉由中心统一复核。

[界面演示](#界面演示) · [接入方式](#接入方式) · [仓库导航](#仓库导航) · [本地构建](#构建管理中心) · [使用备注](#使用备注) · [分文件许可](LICENSE.md)

## D.6.5.1 安卓原生内测

安卓端采用原生控件展示登录、工作台、玩家名单、档案和封禁申诉。人机验证由系统浏览器完成，验证通过后会请求打开 App。浏览器若拦截跳转，可点“返回站点 1147”或手动切回。登录信息留在应用内。

首次绑定 MCSManager、重新签发接入凭据和高级权限设置仍在网站完成。Windows 继续使用 D.6.4.4。自建站点请同步更新中心和验证页，详见[客户端更新与回退](docs/客户端更新与回退.md)。

## D.6.4.4 客户端修复

从工作台、底栏和菜单打开实时玩家或玩家目录时，Android 和 Windows 现在会直接加载内置页面。登录仍有效时，无需在外部浏览器再次登录。旧版客户端请通过“检查客户端更新”升级。

## D.6.4.3 客户端修复

Windows 和 Android 客户端修复了登录时 Cap 验证框能加载、勾选后却被页面策略拦截的问题。每次打开本地工作台都会生成单独的脚本授权，刷新后旧授权失效。

登录前即可点“检查客户端更新”。Android 从 D.6.4.2 起支持“下载并安装”，核验通过后会打开系统安装页。更早版本请手动打开下载好的 APK，按提示覆盖安装。自托管配置请参阅[客户端更新与回退](docs/客户端更新与回退.md)。

## D.6.4 更新

- 首页提供功能预览、管理台登录、客户端下载和玩家申诉入口。申诉指引支持 13 种语言，玩家可复制说明，通过站点公布的渠道联系管理员。
- Windows 和 Android 客户端将工作台资源打包到本地。已有旧版的用户需先手动安装本版，之后可在登录页或工作台检查更新，下载后核对文件大小与 SHA-256。
- 服务器控制台支持先选一台试用服，待回报版本验证通过后再批量下发。玩家目录、称号列表和申诉复核界面同步更新。

[客户端更新与回退](docs/客户端更新与回退.md) · [构建、测试与贡献](docs/贡献与验收.md)

## 界面演示

**服务器控制台**　左侧切换逻辑服，右侧核对回合状态、在线人数和启停归属。图中的经典服由节点守护，游戏插件与守护程序分别显示版本。

[![深色服务器控制台，三台逻辑服中两台正在对局，一台等待开局](docs/screenshots/fleet.png)](docs/screenshots/fleet.png)

以下画面取自本仓库构建的管理网页。服务器、玩家和处罚均为演示数据。点击图片可查看原图。

| 服主工作台 | 实时玩家 |
| --- | --- |
| [![工作台展示节点心跳与常用功能](docs/screenshots/home.png)](docs/screenshots/home.png) | [![实时名单按服务器、阵营和状态筛选](docs/screenshots/live.png)](docs/screenshots/live.png) |
| 查看节点最近一次心跳，从快捷入口进入控制台或封禁管理。 | 按昵称或完整 UID 找到玩家，核对所在服、房间和角色。受保护玩家的操作会受限。 |
| **玩家目录** | **封禁管理与申诉** |
| [![深色玩家目录，显示最近所在服和有效警告](docs/screenshots/players.png)](docs/screenshots/players.png) | [![按分服组查看封禁范围、状态和申诉入口](docs/screenshots/bans.png)](docs/screenshots/bans.png) |
| 玩家离线后仍可按曾用名或 UID 查询档案，查看有效警告和封禁。 | 按分服组查看时，同批同步封禁合并展示。服主或有申诉权限的成员可从有效全局封禁记录提交申诉。 |

### 手机浏览器

| 检查节点 | 搜索在线玩家 | 查看玩家档案入口 |
| :---: | :---: | :---: |
| [![手机深色工作台](docs/screenshots/mobile-home.png)](docs/screenshots/mobile-home.png) | [![手机实时玩家搜索结果](docs/screenshots/mobile-live.png)](docs/screenshots/mobile-live.png) | [![手机玩家目录搜索结果](docs/screenshots/mobile-players.png)](docs/screenshots/mobile-players.png) |

## 接入方式

先确认由谁启动游戏进程，再选择接入方式。

| 现有环境 | 控制台选项 | 使用说明 |
| --- | --- | --- |
| 可以自行安装守护程序，并希望由它启停游戏 | 独立服务器守护 | 守护程序管理进程，游戏插件回报玩家与回合状态。 |
| 已有云面板负责启停，也能运行独立节点 | 云面板与独立节点 | 保留面板的启动方式，独立节点负责同步。 |
| 服务商固定启动命令，只能安装插件 | 仅插件直连 | 无需额外守护程序。需要面板操作时，可在进程管理中绑定 MCSManager，具体功能取决于实例授权。 |

## 仓库导航

| 目录 | 用途 |
| --- | --- |
| [Station.Center](src/Station.Center) | 中心 API、数据库结构、管理工作台和静态资源 |
| [Station.Web](src/Station.Web) | 实时玩家、玩家目录、服务器控制台与审计页面 |
| [Station.Node](src/Station.Node) · [Station.Local](src/Station.Local) · [Station.Setup](src/Station.Setup) | 节点守护、共享组件与安装器 |
| [Station.Game.Classified](src/Station.Game.Classified) · [Station.Game.LabApi](src/Station.Game.LabApi) | 游戏端接入插件 |
| [Station.Chat](src/Station.Chat) | QQ 群助手、指令和群授权说明 |
| [Station.Workbench.Windows](src/Station.Workbench.Windows) · [Station.Player.Windows](src/Station.Player.Windows) · [Station.Player.Android](src/Station.Player.Android) | 桌面与 Android 客户端源码 |
| [tests](tests) | 源码检查、集成测试与环境验证脚本 |

## 构建管理中心

准备 .NET 10 SDK、Node.js 22.12 或更高的兼容版本、npm 和 PostgreSQL。在仓库根目录依次执行以下命令。网页构建会生成中心发布所需的 `wwwroot/v2`。

```powershell
cd src/Station.Web
npm ci
npm run build
cd ../..
dotnet publish src/Station.Center/Station.Center.csproj -c Release -o bin/center
```

首次部署请先创建独立数据库，通过环境变量 `STATION_DB` 提供 PostgreSQL 连接字符串。为本机配置 ASP.NET Core HTTPS 开发证书后，在同一终端运行以下命令。

```powershell
cd bin/center
dotnet Station.Center.dll migrate
dotnet Station.Center.dll --urls https://localhost:5443
```

打开 [本机工作台](https://localhost:5443/workspace.html)。完成邮箱服务配置、注册和验证后，可在中心主机的 `bin/center` 目录执行 `dotnet Station.Center.dll workspace-admin <已验证的平台邮箱>` 授予首个中心管理员权限。请将尖括号和其中的文字一起替换成实际邮箱。

## 使用备注

- **首次接入**　服主创建逻辑服后，在服务器控制台的“安装与接入”中查看本服接入方式。等节点或插件首次回报后，再确认实时名单和权限组的授权范围。
- **游戏内封禁**　服主可在「分服同步组」开启「游戏内封禁同步」，仅向可信的同组服开放。已有名单和单次踢出不联动。先升级中心并执行迁移，再安装 Classified Site 插件 0.9.19。此后新同步的封禁在中心解除时，来源服也会核对并移除对应的原生记录。在「封禁管理」查看确认状态，旧记录或匹配冲突需人工核对。
- **封禁复核**　提交全局封禁时可附 1 至 10 张 PNG 或 JPEG 截图，每张不超过 2 MiB。服主不能直接解除中心全局封禁。中心收到申诉后可在“申诉工单”查看证据并处理。
- **反馈问题**　请在 [Issues](https://github.com/CNKD-TEAM/Station-1147/issues) 说明接入方式、组件版本、复现步骤和预期结果。请先遮盖玩家身份、服务器地址、邀请码和密钥。

### 自托管与验证

- `station.example.org` 是示例域名。部署前请核对中心、客户端、插件和安装器的服务地址，使用自己的域名、证书和签名密钥。
- 游戏程序集、构建工具、安装包和生产配置需自行准备。发布时把两端文件放入中心的 `client-files/`，保持版本、文件名和下载页一致。中心会按实际文件生成校验值。构建其他模块前请检查根目录的 `Build-*.ps1` 及其要求的 `work/` 目录。
- 在仓库根目录执行 `node tests/source-check.cjs` 可检查常见敏感信息和脚本语法。集成测试可能更改数据库或启停进程，请使用隔离环境。

## 许可

Copyright 2026 CNKD

中心服务与网页的自有文件采用 [FSL-1.1-MIT](LICENSES/FSL-1.1-MIT.md)，其余自有代码采用 [Apache-2.0](LICENSES/Apache-2.0.txt)。各文件的适用条款见[许可范围](LICENSE.md)及[逐文件清单](LICENSE-MAP.json)。随附的第三方文件保留[原许可证](THIRD_PARTY_NOTICES.md)。
