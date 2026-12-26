<!-- SPDX-FileCopyrightText: 2026 CNKD -->
<!-- SPDX-License-Identifier: Apache-2.0 -->
# 第三方组件

以下文件随源码保留上游许可。目录为 [vendor/cap](src/Station.Center/wwwroot/vendor/cap)。

| 上游包 | 所含文件 | 许可 |
| --- | --- | --- |
| cap-widget 0.1.65 | `cap.min.js` | [Apache-2.0](LICENSES/Apache-2.0.txt)，[Cap 声明](src/Station.Center/wwwroot/vendor/cap/LICENSE-Cap.txt) |
| @cap.js/wasm 0.0.8 | `cap_wasm_bg.wasm`、`hashwx.wasm` | [Apache-2.0](LICENSES/Apache-2.0.txt)，[Cap 声明](src/Station.Center/wwwroot/vendor/cap/LICENSE-Cap.txt) |
| pako 2.1.0 | `pako_inflate.min.js` | [MIT](src/Station.Center/wwwroot/vendor/cap/LICENSE-pako.txt) 和 [Zlib](src/Station.Center/wwwroot/vendor/cap/LICENSE-zlib.txt) |

## 构建时使用的依赖

- 网页依赖及版本见 [package-lock.json](src/Station.Web/package-lock.json)，包括 Vue、Lucide 等。
- 服务端依赖见 [Station.Center.csproj](src/Station.Center/Station.Center.csproj)，包括 Npgsql、MailKit、SkiaSharp 等。
- 构建插件和客户端需要独立取得相应的游戏程序集、SDK 和工具链。仓库不提供这些文件，也不授予它们的分发权。

重新分发构建产物前，请核对所包含的依赖、图标和原生库的许可及署名要求。
