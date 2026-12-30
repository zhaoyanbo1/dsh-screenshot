# 对话框截图

把系统级框选截图搬进 DSH 对话框：截图按钮就长在输入框左下角的工具行里（在「+」和权限选择器右边），框完区域图片立刻作为附件进入草稿，可以继续补文字再发送。macOS 和 Windows 共用同一份前端与宿主代码。

![工具行里的截图按钮](preview.png)

## 两种模式

| 模式 | 冻结画面 | macOS | Windows |
| --- | --- | --- | --- |
| 隐藏当前窗口（默认） | 不含 DSH 窗口本身，露出窗口下面的内容 | `⌃⌥⌘1` | `Ctrl+Alt+1` |
| 保持窗口可见 | 原样截取整屏，包含 DSH 窗口 | `⌃⌥⌘2` | `Ctrl+Alt+2` |

- 点主按钮 = 用当前模式直接截。
- 点右侧小箭头（或右键主按钮）= 展开模式菜单，可以顺手切换模式；选择会记住（localStorage）。
- 两种模式都能用快捷键触发（窗口聚焦时生效）。

## 交互

- 点按钮后整屏冻结并压暗 → 拖动框选 → `Enter` 确认，`Esc` / 右键 / 5 分钟超时取消。
- 框选时实时显示像素尺寸；小于 8×8 像素的拖动视为误触。
- 完成后图片以附件形式插入输入框，与手动粘贴/拖入图片走同一条通路（同一套缩略图、预览、上传）。
- 鼠标按下时不会抢走编辑器焦点，截完可以直接继续打字；截图进程结束时还会把焦点还给 DSH。
- 出错（没给屏幕录制权限、编译器缺失、超时等）会在按钮上方弹出提示条。

## 实现

四个部分，全部放在这个包内，不依赖外置 app：

1. **宿主半边 `index.js`**（跑在 DSH 里）：提供同源路由 `/dsh-screenshot`：
   - `POST /capture` 跑一次框选（`{ mode: 'hide' | 'keep' }`）；
   - `GET /captures/<id>.png` 取回图片，`GET /status` 看状态；
   - `POST /diag` 记录前端诊断，`GET /diag?lines=N` 读日志；
   - `POST /warmup` 预热编译。
   - 路由注册时声明 `auth: 'required'`：DSH 0.3+ 的 WebServer 准入会在进入处理函数前拒绝不可信或匿名的请求。因此包要求 DSH `^0.3.0-rc.1 || ^0.4.0-rc.2`；DSH 0.2.2 会忽略这一策略。
2. **平台分派**：宿主只按 `process.platform` 选源码、编译器和缓存目录，命令契约完全一致：

   | | macOS | Windows |
   | --- | --- | --- |
   | 源码 | `native/dsh-snip.swift` | `native/dsh-snip.cs` |
   | 编译器 | `xcrun swiftc -O -parse-as-library` | `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe` |
   | 缓存目录 | `~/Library/Caches/dsh-screenshot/` | `%LOCALAPPDATA%\dsh-screenshot\` |
   | 可执行文件 | `dsh-snip` | `dsh-snip.exe` |
   | 额外依赖 | Xcode 命令行工具 | 无（.NET Framework 随 Windows 提供） |

   源码 mtime 比产物新就重编；Windows 上旧 exe 正被运行中的进程锁住时，退化成直接用新编出的临时产物，下次启动再收编。

3. **框选器**：两边都提供 `capture` / `freeze` / `crop` / `window` / `version` 子命令，stdout 逐行输出 JSON：事件行（`host-hidden`、`capture`、`overlays-ready`）加最后一行结果（`{ok:true,width,height,...}` 或 `{ok:false,reason,message}`）。退出码 `0` 成功 / `2` 取消 / `3` 失败 / `64` 参数错误。
   - macOS：ScreenCaptureKit 冻结整屏，每个显示器一个无边框置顶面板（`.nonactivatingPanel` + `screenSaverWindow` 层级），按 `points × backingScaleFactor` 裁剪，`CGImageDestination` 写 PNG。
   - Windows：`BitBlt(SRCCOPY | CAPTUREBLT)` 抓整个虚拟屏幕（多显示器合一的物理像素范围），一个覆盖虚拟屏幕的 `WS_POPUP` 置顶窗口画冻结图、压暗、选框和尺寸角标，`Graphics.FromHdc` 绘制，PNG 用 GDI+ 写盘。进程是 GUI 子系统的，不弹控制台窗口，但 stdout 管道照常可用。
4. **前端半边 `client.js`**：把按钮注册到 `conversation.input.left` 槽位，菜单与提示条用 `createPortal` 挂到 `document.body`；拿到 PNG 后 `new File(...)` → `conversation.createDrafts(sessionId, [file], true)` → `inputActions.addAttachments(ids)`，失败时回退成 `@<缓存路径>` 文本。快捷键按 `navigator.platform` 选组合。

### 「隐藏当前窗口」是怎么做到的

两边都要求画面里不出现 DSH 自己，但系统能力不同：

- **macOS**：用 `CGWindowListCreateImage(.optionOnScreenBelowWindow)` 抓宿主窗口**之下**的画面（该 API 在新 SDK 里只是编译期废弃，运行期仍可用 `dlsym` 取到）。没有隐藏动作，也就没有动画要等，更不会把窗口留在隐藏状态。
- **Windows**：没有「抓某窗口之下」的公开 API，所以按三级策略处理，并在 `host-hidden` 事件里报告用了哪一种：
  1. **DWM cloaking**（`DWMWA_CLOAK`）：最干净，但 DWM 只允许操作**自己进程**的窗口，跨进程返回 `E_ACCESSDENIED`，所以对 DSH 窗口通常不可用；
  2. **移到虚拟屏幕之外**（`SetWindowPos` + `SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE`）：不激活别的窗口、不改 z 序、没有隐藏/还原动画，抓完按原矩形放回。这是实际生效的主力路径；
  3. **`ShowWindow(SW_HIDE)`**：前两种都不行时兜底，会激活别的窗口，因此只在必要时用，恢复时按之前的最大化/最小化状态还原。

  兜住窗口之后先 `DwmFlush()` 再等 80ms 才抓屏，避免抓到还没被摘掉的那一帧。

  还有一个现实问题：跑插件 Host 的是 Electron 的一个子进程，它自己**没有窗口**，画界面的是同一个可执行文件的另一个进程。所以按 `--pid` 找不到可见窗口时，框选器会再按「可执行文件路径相同」把顶层窗口找一遍，否则 hide 模式会找不到东西可藏、画面里就会带上 DSH 自己。

## 权限

- **macOS**：首次截图需要给「DeepSeek Harness」授予 **屏幕录制**（系统设置 → 隐私与安全性 → 屏幕录制）。不需要辅助功能（Accessibility）权限。
- **Windows**：没有屏幕录制权限这一说；如果截图失败，通常是安全软件拦住了 `dsh-snip.exe`，放行即可。

## 缓存与诊断

| 用途 | macOS | Windows |
| --- | --- | --- |
| 原生助手 | `~/Library/Caches/dsh-screenshot/dsh-snip` | `%LOCALAPPDATA%\dsh-screenshot\dsh-snip.exe` |
| 截图 | `…/dsh-screenshot/captures/shot-<id>.png`（保留最近 20 张） | 同左 |
| 诊断 | `…/dsh-screenshot/diag.log` | 同左 |

`GET /dsh-screenshot/status` 会报告当前平台的 `helper.kind`（`swift` / `csharp`）、编译器路径、产物是否存在以及源码是否比产物新，排查「按钮点了没反应」时先看它。
