# dsh-screenshot

[![license](https://img.shields.io/badge/license-MIT-4D6BFE)](LICENSE)
[![dsh](https://img.shields.io/badge/dsh-0.2.2--rc.3%2B-4D6BFE)](https://github.com/deepseek-ai/deepseek-harness)
[![platforms](https://img.shields.io/badge/platforms-macOS%20%7C%20Windows-4D6BFE)]()

> Not on npm: install from the Git spec (`github:zhaoyanbo1/dsh-screenshot`), or add this repository's plugin index in **Plugins → Discover**. Typing the bare package name will 404.

A screenshot button for the [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) composer on **macOS and Windows**: drag-select any region of the screen and the image lands in the draft as an attachment, ready to send with your message.

![The screenshot button in the composer tool row](docs/preview.png)

On Windows the same button sits between the permission selector and the model picker:

![The screenshot button on Windows](docs/preview-windows.png)

## Why

Pasting a screenshot into an agent conversation is a normal part of asking a question about a UI, an error, or a chart — but it usually means switching to another capture app, saving a file, and hunting for it in a file picker. This plugin puts native region capture directly in the composer:

- **Two modes** — capture without the DSH window in the shot (default), or keep the window visible and capture it too.
- **Keyboard-first** — `⌃⌥⌘1` / `⌃⌥⌘2` on macOS, `Ctrl+Alt+1` / `Ctrl+Alt+2` on Windows.
- **No external app** — a small native helper is compiled on first use and runs from the plugin's cache directory: ScreenCaptureKit via `swiftc` on macOS, plain Win32 + GDI via the built-in .NET Framework `csc.exe` on Windows.
- **Same path as a paste** — the PNG becomes a real composer attachment, so thumbnails, previews, and sending behave exactly like a pasted image.
- **Local only** — no network requests, no telemetry, no upload service.

## Install

Requirements, per platform:

| Platform | DSH | Extra toolchain |
| --- | --- | --- |
| **macOS 14+** | 0.2.2-rc.3 or newer, graphical client | Xcode Command Line Tools (or Xcode) — `xcode-select --install` |
| **Windows 10/11** | 0.2.2-rc.3 or newer, graphical client | none — the helper is built by the `.NET Framework` compiler that ships with Windows |

The button lives in the composer tool row, so the TUI has nowhere to put it.

### Pick the profile you actually run

`dsh plugin --profile <name>` installs into one DSH profile directory. The package is **not published to npm**, so every command below installs from the Git spec. Pick the row matching your client:

| You use | Profile | Install command |
| --- | --- | --- |
| **DSH Desktop** (the macOS or Windows app) | `desktop` | `dsh plugin --profile desktop add github:zhaoyanbo1/dsh-screenshot` |
| **dsh web** (browser) | `web` | `dsh plugin --profile web add github:zhaoyanbo1/dsh-screenshot` |
| **TUI** (`dsh` in a terminal) | — | Not supported: without a composer tool row there is no button. |

### From the Plugins page

1. Open **Plugins** in the DSH sidebar.
2. Choose **Add plugin** → **Install a third-party plugin**.
3. Enter `github:zhaoyanbo1/dsh-screenshot` and confirm with **Install**.
4. Restart DeepSeek Harness if the page asks for it.
5. On macOS, allow **Screen Recording** for DeepSeek Harness the first time you capture. Windows has no equivalent permission prompt.

The bundle is enabled on install. If the button does not appear, check that the plugin is switched on in **Plugins → Installed** and restart.

### From the plugin market

The repository ships a format-1 index at `https://raw.githubusercontent.com/zhaoyanbo1/dsh-screenshot/main/market/index.json`. Add it in **Plugins → Discover → Add index source**, then install and update from Discover. Versions install from a pinned Git commit of this repository, so no npm account is involved.

### From a local clone

Point **Add plugin → Install a third-party plugin** at the absolute path of a clone; edits load after a restart, which is the fastest loop while developing.

### Why other hosts refuse to install it

`package.json` declares `dsh.bundle.platforms: ["darwin", "win32"]`, so DSH refuses the install on Linux with `unsupported-platform` instead of mounting a bundle whose native half cannot exist there.

## Usage

The button sits in the composer tool row, to the right of **+**. Click it to capture with the current mode; click the small arrow or right-click the button to switch modes.

| Mode | What ends up in the image | macOS | Windows |
| --- | --- | --- | --- |
| **Capture without this window** (default) | The screen below the DSH window — DSH itself is not in the shot | `⌃⌥⌘1` | `Ctrl+Alt+1` |
| **Capture with window visible** | The screen as displayed, including the DSH window | `⌃⌥⌘2` | `Ctrl+Alt+2` |

The screen freezes and dims; drag a region, then press `Enter` to confirm. `Esc`, a right-click, or a 5-minute timeout cancels. Drags smaller than 8×8 pixels are ignored as accidental clicks. The image is inserted into the draft, not sent — add your text and press send when ready.

## How it works

| Path | Role |
| --- | --- |
| `index.js` | Host half. Serves same-origin routes under `/dsh-screenshot`, compiles and runs the native helper for the current platform, keeps the last 20 captures. |
| `native/dsh-snip.swift` | macOS selector: ScreenCaptureKit freeze frame, one borderless panel per display, dim layer, selection, size badge, PNG export. |
| `native/dsh-snip.cs` | Windows selector: Win32 + GDI virtual-screen capture, one topmost overlay window, dim layer, selection, size badge, PNG export. |
| `client.js` | Client half. Registers the button in `conversation.input.left`, portals the menu and notices, turns the PNG into a composer attachment. |
| `cordis.patch.yml` | Bundle patch that inserts the plugin row. |

Both helpers speak the same command line (`capture`, `freeze`, `crop`, `window`, `version`) and emit the same JSON lines, so `index.js` has no capture-specific branches.

The macOS helper is compiled once to `~/Library/Caches/dsh-screenshot/dsh-snip`; the Windows helper to `%LOCALAPPDATA%\dsh-screenshot\dsh-snip.exe`. Either is rebuilt when its source changes.

"Without this window" differs per platform because the platforms differ:

- **macOS** captures the content *below* the DSH window with `CGWindowListCreateImage(.optionOnScreenBelowWindow)`, so the window is never actually hidden.
- **Windows** has no such API. The helper temporarily parks the window outside the virtual screen (`SetWindowPos`, no activation or z-order change), flushes the compositor, captures, and puts the window back — so the shot shows what was behind it, with no hide animation and no focus loss. If a window refuses to move, it falls back to `ShowWindow(SW_HIDE)` and restores the window afterwards.

Read [docs/DETAIL.md](docs/DETAIL.md) for the full design, routes, and implementation notes.

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| The button is missing | Enable the bundle in **Plugins → Installed**, then restart DSH. |
| "Screen Recording permission is required" (macOS) | System Settings → Privacy & Security → Screen Recording → enable **DeepSeek Harness**, then relaunch the app. |
| "The capture helper is unavailable" on macOS | Install the Command Line Tools: `xcode-select --install`. The first capture can take 10–30 seconds while `swiftc` builds the helper. |
| "The capture helper is unavailable" on Windows | Check that `.NET Framework 4.x` is present (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`); it ships with Windows 10/11 but some stripped-down images remove it. |
| Capture fails or the selector never appears on Windows | Security software may be blocking `dsh-snip.exe`; allow it, then restart DeepSeek Harness. |
| The first capture is slow | Expected: the helper is compiled on first use. Later captures start in well under a second. |
| A region is black or empty | Some DRM-protected players and secure windows cannot be captured by either backend. |
| Stale images or logs | Delete the cache directory (below); it is rebuilt on the next capture. |

Client diagnostics are appended to `diag.log` in the cache directory; the Host also reports helper state at `GET /dsh-screenshot/status`.

To remove the plugin, uninstall it on the **Plugins** page and optionally delete the cache directory above.

## Privacy

Screenshots are written to `~/Library/Caches/dsh-screenshot/captures/` on macOS and `%LOCALAPPDATA%\dsh-screenshot\captures\` on Windows, and served to the DSH web UI over a same-origin localhost route. The plugin makes no outbound network requests and collects no telemetry. Once you send a message, the image is handled by DSH like any other attachment.

## Development

```sh
git clone https://github.com/zhaoyanbo1/dsh-screenshot.git
cd dsh-screenshot

node --check index.js
node --check client.js
node scripts/check.mjs          # manifest, locales, docs, market index
node scripts/native-build.mjs   # compile the native helper for this platform
node scripts/native-smoke.mjs   # CLI contract + PNG checks (+ hide-mode pixel test on Windows)
node scripts/host-smoke.mjs     # exercises every Host route without starting DSH
node scripts/market-index.mjs   # regenerate market/index.json for a release
```

The npm scripts of the same names (`npm run native:build`, `npm run native:smoke`) do the same thing.

To compile the selector by hand:

```sh
# macOS
xcrun swiftc -O -parse-as-library -o /tmp/dsh-snip native/dsh-snip.swift \
  -framework AppKit -framework ScreenCaptureKit -framework CoreGraphics \
  -framework ImageIO -framework UniformTypeIdentifiers -framework CoreText

# Windows (PowerShell)
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe `
  /out:$env:TEMP\dsh-snip.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll `
  native\dsh-snip.cs
```

Debug helpers, both opt-in:

- Start DSH with `DSH_SCREENSHOT_DEBUG=1` to let `POST /dsh-screenshot/capture` accept a `debugRect` (`{x, y, width, height}`, absolute screen coordinates) and skip the interactive selection.
- With the web console open, `window.__dshScreenshot.run('hide' | 'keep')` re-runs a capture and `.report()` posts client diagnostics to the Host log.

## Plugin markets

This repository publishes a format-1 DSH plugin index:

```
https://raw.githubusercontent.com/zhaoyanbo1/dsh-screenshot/main/market/index.json
```

Add it in **Plugins → Discover → Add index source**, then install and update from Discover. Each version installs from a pinned commit of this repository (`git+https://github.com/zhaoyanbo1/dsh-screenshot.git#<sha>`), so publishing means pushing to GitHub — no npm account and no GitHub Pages site is involved. After pushing the code a release should pin, run `node scripts/market-index.mjs` and commit `market/index.json`.

The package is also prepared for the community [awesome-dsh-plugin](https://github.com/awesome-dsh-plugin/awesome-dsh-plugin) catalog.

## License

[MIT](LICENSE)
