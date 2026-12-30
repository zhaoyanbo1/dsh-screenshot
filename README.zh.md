# dsh-screenshot

[English](README.md) | **简体中文**

[![license](https://img.shields.io/badge/license-MIT-4D6BFE)](LICENSE)
[![dsh](https://img.shields.io/badge/dsh-0.3.0--rc.1%20%7C%200.4.0--rc.2%2B-4D6BFE)](https://github.com/deepseek-ai/deepseek-harness)
[![platforms](https://img.shields.io/badge/platforms-macOS%20%7C%20Windows-4D6BFE)]()

> **还没发布到 npm。** 请用 Git 地址（`github:zhaoyanbo1/dsh-screenshot`）安装，或在 **插件 → 发现** 里添加本仓库的插件索引。只填包名会 404。

在 **macOS 和 Windows** 上给 [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) 的对话框加一个截图按钮：框选屏幕任意区域，图片立刻作为附件进入草稿，补一句话就能发。

![工具行里的截图按钮](docs/preview.png)

Windows 上按钮在权限选择器和模型选择器之间：

![Windows 上的截图按钮](docs/preview-windows.png)

**在线页面：** [zhaoyanbo1.github.io/dsh-screenshot](https://zhaoyanbo1.github.io/dsh-screenshot/) —— 中英双语的落地页（中英切换、下载、配置、教程、常见问题），源文件是 [docs/index.html](docs/index.html)。实现细节见 [docs/DETAIL.zh.md](docs/DETAIL.zh.md)。

## 为什么

给 Agent 截图问问题（界面、报错、图表）本来就该是顺手的事，但通常要：切到别的截图工具 → 存成文件 → 再到文件选择器里翻出来。这个插件把系统级框选直接搬进输入框：

- **两种模式**——「隐藏窗口」模式下画面里不出现 DSH 自己；「保留窗口」模式可以把它一起截进去。
- **键盘优先**——macOS 是 `⌃⌥⌘1` / `⌃⌥⌘2`，Windows 是 `Ctrl+Alt+1` / `Ctrl+Alt+2`。
- **不依赖外置 app**——首次使用时现场编译一个小的原生框选器，之后直接从插件缓存目录运行：macOS 用 `swiftc` 编 ScreenCaptureKit 实现，Windows 用系统自带的 .NET Framework `csc.exe` 编纯 Win32 + GDI 实现。
- **和粘贴同一条通路**——PNG 会变成真正的输入框附件，缩略图、预览、发送行为与粘贴图片完全一致。
- **只在本机**——没有联网请求，没有遥测，没有上传服务。

## 下载与安装

三条路，装的是同一个组合包，按你习惯的方式选：

| 方式 | 适合 | 你要做的事 |
| --- | --- | --- |
| **命令行**（最快） | 一条命令、脚本化部署 | `dsh plugin --profile desktop add github:zhaoyanbo1/dsh-screenshot` |
| **插件页面** | 不想开终端 | **插件 → 添加插件 → 安装第三方插件** → 填 Git 地址 |
| **插件市场** | 想以后在界面里更新 | 在 **插件 → 发现 → 添加索引源** 里填下面的索引地址 |

### 环境要求

| 平台 | DSH | 额外工具链 |
| --- | --- | --- |
| **macOS 14+** | 0.3.0-rc.1+（0.3 线）或 0.4.0-rc.2+（0.4 线），带图形客户端 | Xcode 命令行工具（或完整 Xcode）——`xcode-select --install` |
| **Windows 10/11** | 0.3.0-rc.1+（0.3 线）或 0.4.0-rc.2+（0.4 线），带图形客户端 | 无——Windows 自带的 .NET Framework 编译器就能编 |

0.2.4 起不再支持 DSH 0.2.x：DSH 0.2.2 会忽略 WebServer 的路由鉴权（`auth`）策略，而本插件现在显式声明了 `auth: 'required'`。还在 DSH 0.2.x 上请停留在插件 0.2.3，或者把 DSH 升到 0.3 线的 0.3.0-rc.1+ / 0.4 线的 0.4.0-rc.2+。0.2.5 新增对 DSH 0.4.0-rc.2 的支持，同时保留 0.3 支持。

按钮长在输入框工具行里，TUI 没有地方放。

### 先选对 profile

`dsh plugin --profile <名字>` 只是把包装进某个 DSH profile 目录。这个插件**还没发布到 npm**，下面每条命令都从 Git 仓库安装。按你实际在用的客户端选一行：

| 你在用 | profile | 安装命令 |
| --- | --- | --- |
| **DSH 桌面版**（macOS / Windows 应用） | `desktop` | `dsh plugin --profile desktop add github:zhaoyanbo1/dsh-screenshot` |
| **dsh web**（浏览器） | `web` | `dsh plugin --profile web add github:zhaoyanbo1/dsh-screenshot` |
| **TUI**（终端里的 `dsh`） | — | 不支持：没有输入框工具行，按钮无处可放。 |

### 从「插件」页面安装

1. 打开侧边栏的 **插件**。
2. 选择 **添加插件** → **安装第三方插件**。
3. 输入 `github:zhaoyanbo1/dsh-screenshot`，点 **安装**。
4. 如果页面提示需要重启，重启 DeepSeek Harness。
5. macOS 第一次截图时按提示给 DeepSeek Harness 授予 **屏幕录制** 权限；Windows 没有这个权限提示。

安装后组合包默认已启用。按钮没出现时，先确认 **插件 → 已安装** 里它处于开启状态，再重启一次。

### 从插件市场安装

本仓库自带一个 format-1 索引：`https://raw.githubusercontent.com/zhaoyanbo1/dsh-screenshot/main/market/index.json`。在 **插件 → 发现 → 添加索引源** 里填入它，之后在 Discover 里一键安装和更新。每个版本都从本仓库的固定提交安装，不需要 npm 账号。

### 从本地克隆安装

在 **添加插件 → 安装第三方插件** 里填克隆目录的绝对路径即可；改完重启就生效，开发时最快。

### 更新

用同样的地址再装一次，或在 **插件 → 发现** 里点 **更新**（通过索引安装的情况下）。DSH 会保留上一份拷贝直到新版本接管，更新失败不会让你连按钮都没了。更新完随手截一张确认原生框选器能跑——它的源码变了会自动重编。

### 卸载

在 **插件** 页面移除这个组合包。想彻底清干净，再删掉缓存目录（见 [文件与缓存](#文件与缓存)）；下次截图会自动重建。

### 为什么别的系统装不上

`package.json` 里声明了 `dsh.bundle.platforms: ["darwin", "win32"]`，所以 Linux 主机上 DSH 会直接以 `unsupported-platform` 拒绝安装，而不是装上一个原生半边根本不存在的包。

## 使用教程

### 1. 找到按钮

在图形客户端里打开任意一个对话。输入框那一行的 **+** 右边，有一个「四个角括号套着一个圆点」的按钮，就是截图按钮；它右边的箭头用来切模式。

### 2. 一次性授予屏幕录制权限（macOS）

第一次截图会弹系统提示。到 **系统设置 → 隐私与安全性 → 屏幕录制** 里勾选 **DeepSeek Harness**，然后重启应用让权限生效。这是 macOS 的要求，不是插件设置；Windows 不需要。

### 3. 截一张图

1. 点按钮（或按 `⌃⌥⌘1` / Windows 上 `Ctrl+Alt+1`，用的是默认模式）。
2. 整屏冻结并压暗。拖动框出你要的区域。
3. 按 `Enter` 确认。
4. 图片变成缩略图落进你正在写的那条草稿里——还没有发出去。
5. 补上问题，点发送。

`Esc`、右键、或等满五分钟都会取消框选。小于 8×8 像素的拖动视为误触，直接忽略。

### 4. 选模式

点按钮旁边的小箭头，或者右键主按钮：

| 模式 | 截到的画面 | macOS | Windows |
| --- | --- | --- | --- |
| **隐藏窗口后截图**（默认） | DSH 窗口之下的屏幕内容，画面里没有 DSH | `⌃⌥⌘1` | `Ctrl+Alt+1` |
| **保留窗口截图** | 当前屏幕原样，包含 DSH 窗口 | `⌃⌥⌘2` | `Ctrl+Alt+2` |

选择按浏览器来源记住，下一次截图沿用同一模式。

### 5. 多显示器

每块屏幕各有一个框选面板，整个虚拟桌面都能框。macOS 上冻结画面是按屏幕各取一帧，跨屏拖选也能拿到你看到的内容；Windows 上是一整张虚拟屏幕位图，裁剪取自同一帧。

### 6. 重截与查看

同一条草稿里可以连着截很多张，每张都是独立附件。缓存目录保留最近 20 张，草稿里的缩略图点开就是插入的那张 PNG。

## 配置

**没有设置页面，也没有插件配置项**——开箱即用，不需要先填任何东西。下面是可以改的部分和改法。

### 模式与快捷键

| 配置 | 在哪改 | 默认值 |
| --- | --- | --- |
| 截图模式 | 按钮旁的小箭头、右键主按钮，或下面的快捷键 | 隐藏窗口（`hide`） |
| 模式快捷键（macOS） | 固定 | `⌃⌥⌘1` = 隐藏窗口，`⌃⌥⌘2` = 保留窗口 |
| 模式快捷键（Windows） | 固定 | `Ctrl+Alt+1` / `Ctrl+Alt+2` |

快捷键必须带上表里的修饰键，按 `Shift` 不触发。它们同时做两件事：切模式、当场截一张，所以菜单和键盘的状态永远一致。

### 环境变量

| 变量 | 作用 |
| --- | --- |
| `DSH_SCREENSHOT_DEBUG=1` | 让 `POST /dsh-screenshot/capture` 接受 `debugRect`（`{x, y, width, height}`，绝对屏幕坐标），跳过交互式框选。给自动化检查用，默认关闭。 |

在跑 DSH 的那个进程上设置，例如 `DSH_SCREENSHOT_DEBUG=1 dsh web`。

### 文件与缓存

| 项目 | macOS | Windows |
| --- | --- | --- |
| 缓存目录 | `~/Library/Caches/dsh-screenshot` | `%LOCALAPPDATA%\dsh-screenshot` |
| 编译好的框选器 | `.../dsh-snip` | `.../dsh-snip.exe` |
| 截图 | `.../captures/shot-<id>.png` | `.../captures/shot-<id>.png` |
| 诊断日志 | `.../diag.log` | `.../diag.log` |

固定上限、不可配置：缓存只留最近 **20** 张，框选 **5 分钟** 后自动取消，编译框选器的超时是 **180 秒**。删掉缓存目录永远安全——下次截图会重新编译、重新建目录。

### 宿主路由

宿主半边在 `/dsh-screenshot` 下提供这些同源路由。路由注册时显式声明了 `auth: 'required'`，所以宿主会先检查请求来源与认证，再交给处理函数：

| 方法 | 路径 | 作用 |
| --- | --- | --- |
| `GET` | `/dsh-screenshot/status`、`/dsh-screenshot/` | 平台、是否受支持、框选器路径与状态、缓存路径 |
| `POST` | `/dsh-screenshot/capture` | 执行一次截图（`mode`：`hide` \| `keep`，可选 `debugRect`） |
| `POST` | `/dsh-screenshot/warmup` | 只编译框选器，不截图 |
| `POST` | `/dsh-screenshot/diag` | 把一条前端诊断写进 `diag.log` |
| `GET` | `/dsh-screenshot/diag?lines=200` | 读 `diag.log` 尾部 |
| `GET` | `/dsh-screenshot/captures/<id>.png` | 取某张截图的 PNG（被清理后返回 404） |

从外部确认安装状态最快的办法就是打 `/status`：按钮没渲染出来时它照样有响应。

## 工作原理

| 路径 | 作用 |
| --- | --- |
| `index.js` | 宿主半边：提供 `/dsh-screenshot` 下的同源路由，按平台编译并运行原生框选器，保留最近 20 张截图。 |
| `native/dsh-snip.swift` | macOS 框选器：ScreenCaptureKit 冻结画面，每个显示器一个无边框面板，负责压暗、选框、尺寸角标和 PNG 导出。 |
| `native/dsh-snip.cs` | Windows 框选器：Win32 + GDI 抓整个虚拟屏幕，一个置顶 overlay 窗口负责压暗、选框、尺寸角标和 PNG 导出。 |
| `client.js` | 前端半边：把按钮注册到 `conversation.input.left`，用 Portal 挂菜单与提示，最后把 PNG 变成输入框附件。 |
| `cordis.patch.yml` | 插入插件行的组合包补丁。 |

两个原生助手共用同一套命令行（`capture`、`freeze`、`crop`、`window`、`version`）和同一套 JSON 事件，所以 `index.js` 里没有针对截屏实现的分支。

macOS 的框选器首次使用时编译到 `~/Library/Caches/dsh-screenshot/dsh-snip`；Windows 的编译到 `%LOCALAPPDATA%\dsh-screenshot\dsh-snip.exe`。源码改动后会自动重编。

「隐藏窗口」在两个平台的实现不同，因为系统能力不同：

- **macOS** 用 `CGWindowListCreateImage(.optionOnScreenBelowWindow)` 直接抓宿主窗口**之下**的画面，窗口从来没被真正藏起来。
- **Windows** 没有等价 API。框选器先把窗口临时挪到虚拟屏幕之外（`SetWindowPos`，不激活、不改 z 序），冲刷一次合成器再抓屏，然后原样放回——所以画面就是原来窗口下面的内容，没有隐藏动画，也不会丢焦点。万一某个窗口拒绝移动，才降级成 `ShowWindow(SW_HIDE)`，抓完再恢复。

完整设计、路由和实现细节见 [docs/DETAIL.zh.md](docs/DETAIL.zh.md)。

## 常见问题

| 现象 | 处理 |
| --- | --- |
| 找不到按钮 | 到 **插件 → 已安装** 启用这个组合包，然后重启 DSH。 |
| 提示需要「屏幕录制」权限（macOS） | 系统设置 → 隐私与安全性 → 屏幕录制 → 勾选 **DeepSeek Harness**，然后重启应用。 |
| 提示截图组件不可用（macOS） | 安装命令行工具：`xcode-select --install`。首次截图需要 10–30 秒编译框选器。 |
| 提示截图组件不可用（Windows） | 确认 `.NET Framework 4.x` 还在（`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`）；Win10/11 自带，但精简版系统可能被删。 |
| Windows 上截图失败或框选器不出现 | 可能被安全软件拦了 `dsh-snip.exe`：放行后重启 DeepSeek Harness。 |
| 第一次截图很慢 | 正常，首次要编译；之后每次启动通常在 1 秒以内。 |
| 某块区域是全黑 | 部分 DRM 视频和受保护窗口不允许抓取（两个平台都一样）。 |
| 想清掉旧图或日志 | 删除上面的缓存目录，下次截图会重新生成。 |
| DSH 升级后按钮不见了 | 看已装版本的 `engines.dsh` 是否覆盖你当前的 DSH；更新组合包后重启。 |

前端诊断写入缓存目录下的 `diag.log`；宿主也会在 `GET /dsh-screenshot/status` 报告框选器状态。

## 隐私

截图在 macOS 上写入 `~/Library/Caches/dsh-screenshot/captures/`，在 Windows 上写入 `%LOCALAPPDATA%\dsh-screenshot\captures\`，只通过同源的 localhost 路由提供给 DSH 前端。插件不发起任何外部网络请求，也不收集遥测。发送消息后，图片按 DSH 的普通附件流程处理。

## 开发

```sh
git clone https://github.com/zhaoyanbo1/dsh-screenshot.git
cd dsh-screenshot

node --check index.js
node --check client.js
node scripts/check.mjs          # 清单、locale、文档、插件索引
node scripts/native-build.mjs   # 编译当前平台的原生框选器
node scripts/native-smoke.mjs   # 命令行契约 + PNG 校验（Windows 上还验证 hide 模式的像素结果）
node scripts/host-smoke.mjs     # 不启动 DSH，直接把宿主路由挂到本机端口跑一遍
node scripts/market-index.mjs   # 发版时重新生成 market/index.json
```

`npm run native:build`、`npm run native:smoke` 与上面几条等价。

手动编译框选器：

```sh
# macOS
xcrun swiftc -O -parse-as-library -o /tmp/dsh-snip native/dsh-snip.swift \
  -framework AppKit -framework ScreenCaptureKit -framework CoreGraphics \
  -framework ImageIO -framework UniformTypeIdentifiers -framework CoreText

# Windows（PowerShell）
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe `
  /out:$env:TEMP\dsh-snip.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll `
  native\dsh-snip.cs
```

两个需要显式开启的调试入口：

- 用 `DSH_SCREENSHOT_DEBUG=1` 启动 DSH 后，`POST /dsh-screenshot/capture` 才接受 `debugRect`（`{x, y, width, height}`，绝对屏幕坐标），跳过交互式框选。
- 打开 Web 控制台后，`window.__dshScreenshot.run('hide' | 'keep')` 可以复跑一次截图，`.report()` 会把前端诊断写到宿主日志。

落地页是一个自包含的单文件 [docs/index.html](docs/index.html)，已经用 GitHub Pages 从 `main` 分支的 `docs` 目录发布：[zhaoyanbo1.github.io/dsh-screenshot](https://zhaoyanbo1.github.io/dsh-screenshot/)。本地直接打开该文件即可预览；`node scripts/check.mjs` 会校验每一条可翻译文案都有对应的中文，以及页面引用的每个资源都存在。

## 插件市场

本仓库发布一个 format-1 的 DSH 插件索引：

```
https://raw.githubusercontent.com/zhaoyanbo1/dsh-screenshot/main/market/index.json
```

在 **插件 → 发现 → 添加索引源** 里填入该地址，就能从 Discover 安装和更新。每个版本都从本仓库的固定提交安装（`git+https://github.com/zhaoyanbo1/dsh-screenshot.git#<sha>`），所以「发布」就是把代码推到 GitHub——不需要 npm 账号，也不需要 GitHub Pages。推完要作为版本 pin 的代码后运行 `node scripts/market-index.mjs`，并提交 `market/index.json`。

插件也已按社区 [awesome-dsh-plugin](https://github.com/awesome-dsh-plugin/awesome-dsh-plugin) 目录的要求整理好，等待收录。

## 许可证

[MIT](LICENSE)
