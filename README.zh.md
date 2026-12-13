# dsh-screenshot

[![license](https://img.shields.io/badge/license-MIT-4D6BFE)](LICENSE)
[![dsh](https://img.shields.io/badge/dsh-0.2.2--rc.3%2B-4D6BFE)](https://github.com/deepseek-ai/deepseek-harness)
[![platforms](https://img.shields.io/badge/platforms-macOS%20%7C%20Windows-4D6BFE)]()

> 还没发布到 npm：请用 Git 地址（`github:zhaoyanbo1/dsh-screenshot`）安装，或在 **插件 → 发现** 里添加本仓库的插件索引。只填包名会 404。

[English](README.md) | 中文

在 **macOS 和 Windows** 上给 [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) 的对话框加一个截图按钮：框选屏幕任意区域，图片立刻作为附件进入草稿，补一句话就能发。

![工具行里的截图按钮](docs/preview.png)

Windows 上按钮在权限选择器和模型选择器之间：

![Windows 上的截图按钮](docs/preview-windows.png)

## 为什么

给 Agent 截图问问题（界面、报错、图表）本来就该是顺手的事，但通常要：切到别的截图工具 → 存成文件 → 再到文件选择器里翻出来。这个插件把系统级框选直接搬进输入框：

- **两种模式**——「隐藏窗口」模式下画面里不出现 DSH 自己；「保留窗口」模式可以把它一起截进去。
- **键盘优先**——macOS 是 `⌃⌥⌘1` / `⌃⌥⌘2`，Windows 是 `Ctrl+Alt+1` / `Ctrl+Alt+2`。
- **不依赖外置 app**——首次使用时现场编译一个小的原生框选器，之后直接从插件缓存目录运行：macOS 用 `swiftc` 编 ScreenCaptureKit 实现，Windows 用系统自带的 .NET Framework `csc.exe` 编纯 Win32 + GDI 实现。
- **和粘贴同一条通路**——PNG 会变成真正的输入框附件，缩略图、预览、发送行为与粘贴图片完全一致。
- **只在本机**——没有联网请求，没有遥测，没有上传服务。

## 安装

按平台看要求：

| 平台 | DSH | 额外工具链 |
| --- | --- | --- |
| **macOS 14+** | 0.2.2-rc.3 或更新版本，带图形客户端 | Xcode 命令行工具（或完整 Xcode）——`xcode-select --install` |
| **Windows 10/11** | 0.2.2-rc.3 或更新版本，带图形客户端 | 无——Windows 自带的 .NET Framework 编译器就能编 |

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

### 为什么别的系统装不上

`package.json` 里声明了 `dsh.bundle.platforms: ["darwin", "win32"]`，所以 Linux 主机上 DSH 会直接以 `unsupported-platform` 拒绝安装，而不是装上一个原生半边根本不存在的包。

## 使用

按钮在输入框左下角的工具行里，位于 **+** 右边。点主按钮按当前模式直接截；点右侧小箭头或右键主按钮可以切换模式。

| 模式 | 截到的画面 | macOS | Windows |
| --- | --- | --- | --- |
| **隐藏窗口后截图**（默认） | DSH 窗口之下的屏幕内容，画面里没有 DSH | `⌃⌥⌘1` | `Ctrl+Alt+1` |
| **保留窗口截图** | 当前屏幕原样，包含 DSH 窗口 | `⌃⌥⌘2` | `Ctrl+Alt+2` |

点按钮后整屏冻结并压暗，拖动框选，按 `Enter` 确认；`Esc`、右键或 5 分钟超时会取消。小于 8×8 像素的拖动视为误触。图片只插入草稿，不会自动发送。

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
| 想清掉旧图或日志 | 删除下面的缓存目录，下次截图会重新生成。 |

前端诊断写入缓存目录下的 `diag.log`；宿主也会在 `GET /dsh-screenshot/status` 报告框选器状态。

卸载：在 **插件** 页面卸载，再按需删除上面的缓存目录。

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

## 插件市场

本仓库发布一个 format-1 的 DSH 插件索引：

```
https://raw.githubusercontent.com/zhaoyanbo1/dsh-screenshot/main/market/index.json
```

在 **插件 → 发现 → 添加索引源** 里填入该地址，就能从 Discover 安装和更新。每个版本都从本仓库的固定提交安装（`git+https://github.com/zhaoyanbo1/dsh-screenshot.git#<sha>`），所以「发布」就是把代码推到 GitHub——不需要 npm 账号，也不需要 GitHub Pages。推完要作为版本 pin 的代码后运行 `node scripts/market-index.mjs`，并提交 `market/index.json`。

插件也已按社区 [awesome-dsh-plugin](https://github.com/awesome-dsh-plugin/awesome-dsh-plugin) 目录的要求整理好，等待收录。

## 许可证

[MIT](LICENSE)
