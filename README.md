<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: Apache-2.0 -->
# Station 1147

**署名团队 · CNKD**　　**制作人员 · Cola**

Station 1147 是一套多服游戏管理系统。服主可以在同一个工作台查看实时玩家、管理分服和追踪处罚记录。中心管理员可以复核全局封禁、处理申诉，并通过审计记录追溯操作。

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

## 自托管与验证

- `station.example.org` 是示例域名。部署前请核对中心、客户端、插件和安装器的服务地址，使用自己的域名、证书和签名密钥。
- 游戏程序集、构建工具、安装包和生产配置需自行准备。下载页的客户端文件和校验值应在发布自有安装包时同步更新。构建其他模块前请检查根目录的 `Build-*.ps1` 及其要求的 `work/` 目录。
- 在仓库根目录执行 `node tests/source-check.cjs` 可检查常见敏感信息和脚本语法。集成测试可能更改数据库或启停进程，请使用隔离环境。

## 许可

Copyright 2026 CNKD

中心服务与网页的自有文件采用 [FSL-1.1-MIT](LICENSES/FSL-1.1-MIT.md)，其余自有代码采用 [Apache-2.0](LICENSES/Apache-2.0.txt)。各文件的适用条款见[许可范围](LICENSE.md)及[逐文件清单](LICENSE-MAP.json)。随附的第三方文件保留[原许可证](THIRD_PARTY_NOTICES.md)。
