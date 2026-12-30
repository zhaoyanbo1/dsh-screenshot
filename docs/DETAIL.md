# Composer screenshot

Native region capture inside the DSH composer. The button lives in the composer tool row (right of **+**, next to the permission selector); once you release the mouse the image becomes a draft attachment and you can keep typing. macOS and Windows share the same client and Host code.

![The screenshot button in the composer tool row](preview.png)

## Modes

| Mode | Frozen frame | macOS | Windows |
| --- | --- | --- | --- |
| Hide this window (default) | Everything below the DSH window — DSH itself is not in the shot | `⌃⌥⌘1` | `Ctrl+Alt+1` |
| Keep the window visible | The screen as displayed, including the DSH window | `⌃⌥⌘2` | `Ctrl+Alt+2` |

- The main button captures with the current mode.
- The caret (or a right-click on the button) opens the mode menu; the choice is remembered in localStorage.
- Both modes are reachable from the keyboard while the window is focused.

## Interaction

- The screen freezes and dims; drag a region, press `Enter` to confirm. `Esc`, a right-click, or a 5-minute timeout cancels.
- The selection size is shown in pixels; drags below 8×8 pixels are treated as accidental clicks.
- The PNG is inserted as a draft attachment through the same path as a pasted or dropped image (same thumbnail, preview and upload handling).
- Mouse down does not steal focus from the editor, so you can keep typing; when the helper exits it hands focus back to DSH.
- Failures (missing permission, missing compiler, timeout, …) surface as a toast above the button.

## Implementation

Four parts, all inside this package — no external app:

1. **Host half `index.js`** (runs inside DSH) serves same-origin routes under `/dsh-screenshot`:
   - `POST /capture` runs one selection (`{ mode: 'hide' | 'keep' }`);
   - `GET /captures/<id>.png` returns the image, `GET /status` reports helper state;
   - `POST /diag` records client diagnostics, `GET /diag?lines=N` reads them;
   - `POST /warmup` compiles the helper ahead of time.
   - the route is registered with `auth: 'required'`: DSH 0.3+'s web-server admission rejects untrusted or anonymous requests before the handler runs. The bundle therefore requires DSH `^0.3.0-rc.1 || ^0.4.0-rc.2`; DSH 0.2.2 ignores this policy.
2. **Platform dispatch** — the Host only branches on `process.platform` to pick source, compiler and cache directory; the command line is identical:

   | | macOS | Windows |
   | --- | --- | --- |
   | Source | `native/dsh-snip.swift` | `native/dsh-snip.cs` |
   | Compiler | `xcrun swiftc -O -parse-as-library` | `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe` |
   | Cache | `~/Library/Caches/dsh-screenshot/` | `%LOCALAPPDATA%\dsh-screenshot\` |
   | Binary | `dsh-snip` | `dsh-snip.exe` |
   | Extra toolchain | Xcode Command Line Tools | none (.NET Framework ships with Windows) |

   A newer source timestamp triggers a rebuild. On Windows a running helper may hold a lock on the previous `.exe`; in that case the freshly built temporary binary is used until the next start can take it over.

3. **Selector** — both implementations expose `capture` / `freeze` / `crop` / `window` / `version` and stream JSON on stdout: event lines (`host-hidden`, `capture`, `overlays-ready`) plus a final result line (`{ok:true,width,height,…}` or `{ok:false,reason,message}`). Exit codes: `0` ok, `2` cancelled, `3` failed, `64` bad arguments.
   - macOS: ScreenCaptureKit freezes every display, one borderless panel per screen (`.nonactivatingPanel` at `screenSaverWindow` level) draws the frozen frame, dim layer, selection and size badge; cropping uses `points × backingScaleFactor` and `CGImageDestination` writes the PNG.
   - Windows: `BitBlt(SRCCOPY | CAPTUREBLT)` grabs the whole virtual screen (all monitors as one physical-pixel surface); a single `WS_POPUP` topmost window over the virtual screen draws the frozen frame, dim layer, selection and size badge with GDI+, and GDI+ writes the PNG. The binary is a GUI-subsystem process, so no console window flashes, while redirected stdout still works.

4. **Client half `client.js`** registers the button into `conversation.input.left`, portals the menu and toasts onto `document.body`, and turns the PNG into an attachment with `new File(...)` → `conversation.createDrafts(sessionId, [file], true)` → `inputActions.addAttachments(ids)`, falling back to an `@<cache path>` mention. Shortcuts are chosen from `navigator.platform`.

### How "hide this window" works

Both platforms keep DSH out of the shot, but the system capabilities differ:

- **macOS** captures the content *below* the host window with `CGWindowListCreateImage(.optionOnScreenBelowWindow)` (deprecated at compile time in new SDKs, still reachable at runtime through `dlsym`). Nothing is hidden, so there is no animation to wait for and no window left hidden.
- **Windows** has no equivalent public API, so the helper tries three strategies and reports the one it used in the `host-hidden` event:
  1. **DWM cloaking** (`DWMWA_CLOAK`) — the cleanest, but DWM only lets a process cloak *its own* windows; cross-process calls return `E_ACCESSDENIED`, so it is normally unavailable for the DSH window;
  2. **Parking the window outside the virtual screen** (`SetWindowPos` with `SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE`) — no activation change, no z-order change, no hide animation; the window is restored to its exact rectangle right after the capture. This is the path that normally runs;
  3. **`ShowWindow(SW_HIDE)`** as a last resort — it activates another window, so it is only used when 1 and 2 fail, and the previous maximized/minimized state is restored afterwards.

  After hiding, the helper calls `DwmFlush()` and waits 80 ms before the `BitBlt`, so it cannot capture a frame that still contains the window.

  One practical wrinkle: the process running the plugin Host is an Electron child process with no window of its own — the window belongs to another process with the same executable. When `--pid` yields no visible window, the helper looks for top-level windows by executable path as well; otherwise hide mode would have nothing to move out of the way and DSH would end up in the shot.

## Permissions

- **macOS**: the first capture requires **Screen Recording** for DeepSeek Harness (System Settings → Privacy & Security → Screen Recording). No Accessibility permission is needed.
- **Windows**: there is no screen-recording permission. If a capture fails, security software is the usual cause — allow `dsh-snip.exe`.

## Cache and diagnostics

| Purpose | macOS | Windows |
| --- | --- | --- |
| Helper binary | `~/Library/Caches/dsh-screenshot/dsh-snip` | `%LOCALAPPDATA%\dsh-screenshot\dsh-snip.exe` |
| Captures | `…/dsh-screenshot/captures/shot-<id>.png` (last 20 kept) | same |
| Diagnostics | `…/dsh-screenshot/diag.log` | same |

`GET /dsh-screenshot/status` reports `helper.kind` (`swift` or `csharp`), the compiler path, whether the binary exists, and whether the source is newer than it — the first place to look when the button does nothing.
