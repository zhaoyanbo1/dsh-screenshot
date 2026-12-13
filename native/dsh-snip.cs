// dsh-snip —— 为 dsh-screenshot 插件服务的原生框选截屏器（Win32 + GDI+）。
//
// 与 macOS 版 native/dsh-snip.swift 保持同一套命令行契约，宿主半边无需分支处理：
//   capture --mode hide|keep --out <png> --pid <pid> [--timeout-ms ms] [--rect x,y,w,h]
//   freeze  --out <png>
//   crop    --out <png> --rect x,y,w,h
//   version
//
// 约定：最后一行 stdout 一定是单行 JSON。中途的事件行（host-hidden / capture /
// overlays-ready）也是 JSON。GUI 子系统进程（/target:winexe）不弹控制台窗口，
// 但 stdout/stderr 在被父进程重定向时仍然可用。
//
// 退出码：0 成功 / 2 取消 / 3 失败 / 64 参数错误。
//
// 只用 C# 5 语法：这个文件由 Windows 自带的
// C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe 现场编译，那个编译器
// 不支持字符串插值、表达式体成员、nameof、?. 等新语法。不要升级语法。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DshSnip
{
    // ========================================================================
    // 输出
    // ========================================================================

    /// <summary>JSON 输出与退出码。</summary>
    internal static class Output
    {
        internal const int Ok = 0;
        internal const int Cancel = 2;
        internal const int Failure = 3;
        internal const int Usage = 64;

        private static readonly object Gate = new object();

        /// <summary>把字符串转成 JSON 字面量（含两侧引号）。</summary>
        internal static string Str(string value)
        {
            if (value == null) return "null";
            StringBuilder text = new StringBuilder(value.Length + 2);
            text.Append('"');
            for (int index = 0; index < value.Length; index++)
            {
                char unit = value[index];
                switch (unit)
                {
                    case '"': text.Append("\\\""); break;
                    case '\\': text.Append("\\\\"); break;
                    case '\b': text.Append("\\b"); break;
                    case '\f': text.Append("\\f"); break;
                    case '\n': text.Append("\\n"); break;
                    case '\r': text.Append("\\r"); break;
                    case '\t': text.Append("\\t"); break;
                    default:
                        if (unit < ' ')
                        {
                            text.Append("\\u").Append(((int)unit).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            text.Append(unit);
                        }
                        break;
                }
            }
            text.Append('"');
            return text.ToString();
        }

        /// <summary>把整数转成 JSON 字面量。</summary>
        internal static string Num(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>把小数值转成 JSON 字面量（用点号做小数点）。</summary>
        internal static string Num(double value)
        {
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        /// <summary>向 stdout 写一行 JSON（每行一条，宿主逐行解析）。</summary>
        internal static void Emit(string json)
        {
            lock (Gate)
            {
                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");
                    Stream output = Console.OpenStandardOutput();
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush();
                }
                catch
                {
                    // 父进程可能已经关闭管道；输出失败不该让进程崩掉。
                }
            }
        }

        /// <summary>写一条失败结果并返回退出码 3。</summary>
        internal static int Fail(string reason, string message)
        {
            Emit("{\"ok\":false,\"reason\":" + Str(reason) + ",\"message\":" + Str(message ?? "") + "}");
            return Failure;
        }

        /// <summary>写一条 stderr 诊断（不影响 stdout 的 JSON 契约）。</summary>
        internal static void Trace(string message)
        {
            try
            {
                Console.Error.WriteLine("dsh-snip: " + message);
                Console.Error.Flush();
            }
            catch
            {
                // 同上。
            }
        }
    }

    // ========================================================================
    // Win32
    // ========================================================================

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public int fErase;
        public RECT rcPaint;
        public int fRestore;
        public int fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WNDCLASSEX
    {
        public int cbSize;
        public int style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    /// <summary>user32 / kernel32 / dwmapi 的原生调用集合。</summary>
    internal static class Native
    {
        internal const int SM_XVIRTUALSCREEN = 76;
        internal const int SM_YVIRTUALSCREEN = 77;
        internal const int SM_CXVIRTUALSCREEN = 78;
        internal const int SM_CYVIRTUALSCREEN = 79;

        internal const uint WM_PAINT = 0x000F;
        internal const uint WM_KEYDOWN = 0x0100;
        internal const uint WM_SYSKEYDOWN = 0x0104;
        internal const uint WM_SETCURSOR = 0x0020;
        internal const uint WM_TIMER = 0x0113;
        internal const uint WM_DESTROY = 0x0002;
        internal const uint WM_ERASEBKGND = 0x0014;
        internal const uint WM_MOUSEMOVE = 0x0200;
        internal const uint WM_LBUTTONDOWN = 0x0201;
        internal const uint WM_LBUTTONUP = 0x0202;
        internal const uint WM_RBUTTONDOWN = 0x0204;
        internal const uint WM_DISPLAYCHANGE = 0x007E;

        internal const int VK_RETURN = 0x0D;
        internal const int VK_ESCAPE = 0x1B;

        internal const int GWL_EXSTYLE = -20;
        internal const int WS_EX_TOOLWINDOW = 0x00000080;
        internal const int WS_EX_TOPMOST = 0x00000008;
        internal const uint WS_POPUP = 0x80000000;
        internal const uint WS_VISIBLE = 0x10000000;

        internal const int SW_HIDE = 0;
        internal const int SW_SHOW = 5;
        internal const int SW_SHOWNOACTIVATE = 4;

        internal static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        internal const uint SWP_SHOWWINDOW = 0x0040;
        internal const uint SWP_NOACTIVATE = 0x0010;
        internal const uint SWP_NOSIZE = 0x0001;
        internal const uint SWP_NOZORDER = 0x0004;

        internal const int SW_SHOWMAXIMIZED = 3;

        internal const int IDC_CROSS = 32515;
        internal const int DWMWA_CLOAK = 13;

        internal delegate IntPtr WndProcDelegate(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);
        internal delegate bool EnumWindowsDelegate(IntPtr hWnd, IntPtr lParam);
        internal delegate bool MonitorEnumDelegate(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern ushort RegisterClassEx(ref WNDCLASSEX windowClass);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr CreateWindowEx(
            int exStyle, string className, string windowName, uint style,
            int x, int y, int width, int height,
            IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        internal static extern IntPtr DefWindowProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        internal static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern bool ShowWindow(IntPtr hWnd, int command);

        [DllImport("user32.dll")]
        internal static extern bool UpdateWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern IntPtr SetActiveWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern int GetMessage(out MSG message, IntPtr hWnd, uint min, uint max);

        [DllImport("user32.dll")]
        internal static extern bool TranslateMessage(ref MSG message);

        [DllImport("user32.dll")]
        internal static extern IntPtr DispatchMessage(ref MSG message);

        [DllImport("user32.dll")]
        internal static extern void PostQuitMessage(int code);

        [DllImport("user32.dll")]
        internal static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT paint);

        [DllImport("user32.dll")]
        internal static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT paint);

        [DllImport("user32.dll")]
        internal static extern bool InvalidateRect(IntPtr hWnd, IntPtr rect, bool erase);

        [DllImport("user32.dll")]
        internal static extern bool InvalidateRect(IntPtr hWnd, ref RECT rect, bool erase);

        [DllImport("user32.dll")]
        internal static extern IntPtr SetTimer(IntPtr hWnd, IntPtr id, uint elapse, IntPtr handler);

        [DllImport("user32.dll")]
        internal static extern bool KillTimer(IntPtr hWnd, IntPtr id);

        [DllImport("user32.dll")]
        internal static extern IntPtr SetCursor(IntPtr cursor);

        [DllImport("user32.dll")]
        internal static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

        [DllImport("user32.dll")]
        internal static extern IntPtr SetCapture(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        internal static extern bool EnumWindows(EnumWindowsDelegate callback, IntPtr param);

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        internal static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        internal static extern int GetWindowLong(IntPtr hWnd, int index);

        [DllImport("user32.dll")]
        internal static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        internal static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumDelegate callback, IntPtr param);

        [DllImport("user32.dll")]
        internal static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("kernel32.dll")]
        internal static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmFlush();

        [DllImport("user32.dll")]
        internal static extern bool SetProcessDpiAwarenessContext(IntPtr context);

        [DllImport("shcore.dll")]
        internal static extern int SetProcessDpiAwareness(int awareness);

        [DllImport("user32.dll")]
        internal static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        internal static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

        [DllImport("gdi32.dll", SetLastError = true)]
        internal static extern bool BitBlt(
            IntPtr destination, int destinationX, int destinationY, int width, int height,
            IntPtr source, int sourceX, int sourceY, uint rasterOperation);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        internal static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [DllImport("gdi32.dll")]
        internal static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateSolidBrush(uint color);

        [DllImport("user32.dll")]
        internal static extern int FrameRect(IntPtr hdc, ref RECT rect, IntPtr brush);

        [DllImport("user32.dll")]
        internal static extern int FillRect(IntPtr hdc, ref RECT rect, IntPtr brush);

        internal const uint SRCCOPY = 0x00CC0020;
        internal const uint CAPTUREBLT = 0x40000000;
    }

    // ========================================================================
    // 屏幕几何 / 抓屏
    // ========================================================================

    /// <summary>虚拟屏幕（所有显示器并集）的物理像素范围。</summary>
    internal struct VirtualScreen
    {
        internal Rectangle Bounds;

        /// <summary>读当前虚拟屏幕范围；拿不到时退回主屏尺寸。</summary>
        internal static VirtualScreen Read()
        {
            VirtualScreen screen = new VirtualScreen();
            int x = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN);
            int y = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            int width = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN);
            int height = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
            if (width < 8 || height < 8)
            {
                x = 0;
                y = 0;
                width = 1024;
                height = 768;
            }
            screen.Bounds = new Rectangle(x, y, width, height);
            return screen;
        }
    }

    /// <summary>抓屏与显示器计数。</summary>
    internal static class ScreenCapture
    {
        /// <summary>
        /// 抓取整个虚拟屏幕。CAPTUREBLT 让分层窗口（部分菜单、提示）也能进画面；
        /// 鼠标指针不会被 GDI 抓进去，与 macOS 版一致。
        /// </summary>
        internal static Bitmap CaptureVirtualScreen(Rectangle bounds)
        {
            Bitmap image = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            try
            {
                // 不走 Graphics.CopyFromScreen：那个重载会校验 CopyPixelOperation 必须是
                // 单个枚举值，而我们需要 SRCCOPY | CAPTUREBLT 这个组合位。
                using (Graphics graphics = Graphics.FromImage(image))
                {
                    IntPtr targetDc = graphics.GetHdc();
                    IntPtr screenDc = Native.GetDC(IntPtr.Zero);
                    try
                    {
                        bool copied = Native.BitBlt(
                            targetDc, 0, 0, bounds.Width, bounds.Height,
                            screenDc, bounds.X, bounds.Y,
                            Native.SRCCOPY | Native.CAPTUREBLT);
                        if (!copied)
                        {
                            int code = Marshal.GetLastWin32Error();
                            throw new InvalidOperationException("BitBlt 失败：" + code.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                    finally
                    {
                        if (screenDc != IntPtr.Zero) Native.ReleaseDC(IntPtr.Zero, screenDc);
                        graphics.ReleaseHdc(targetDc);
                    }
                }
                return image;
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        /// <summary>数一下当前有几个显示器（只用于 overlays-ready 事件）。</summary>
        internal static int MonitorCount()
        {
            int count = 0;
            Native.MonitorEnumDelegate callback = delegate(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data)
            {
                count++;
                return true;
            };
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            return count < 1 ? 1 : count;
        }
    }

    // ========================================================================
    // 宿主窗口
    // ========================================================================

    /// <summary>按进程找宿主窗口，以及「让窗口从画面里消失」。</summary>
    internal static class HostWindow
    {
        /// <summary>
        /// 找目标进程面积最大的可见顶层窗口。DSH 桌面版是 Electron，
        /// pid 下还有一堆隐藏/辅助窗口，所以按面积挑主窗口。
        ///
        /// 注意：跑插件 Host 的是 Electron 的一个子进程，它自己**没有窗口**，
        /// 真正画界面的是同一个可执行文件的另一个进程。所以按 pid 找不到时，
        /// 再按「可执行文件路径相同」兜一次——不然 hide 模式会找不到窗口可藏。
        /// </summary>
        internal static IntPtr LargestWindowForProcess(int processId)
        {
            IntPtr exact = LargestVisible(processId, null);
            if (exact != IntPtr.Zero) return exact;

            string imagePath = ImagePath((uint)processId);
            if (string.IsNullOrEmpty(imagePath)) return IntPtr.Zero;
            return LargestVisible(0, imagePath);
        }

        private static readonly Dictionary<uint, string> ImagePaths = new Dictionary<uint, string>();

        /// <summary>读进程的可执行文件完整路径（读不到返回 null）。</summary>
        private static string ImagePath(uint processId)
        {
            string cached;
            if (ImagePaths.TryGetValue(processId, out cached)) return cached;
            string path = null;
            // PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
            IntPtr handle = Native.OpenProcess(0x1000, false, processId);
            if (handle != IntPtr.Zero)
            {
                try
                {
                    StringBuilder buffer = new StringBuilder(1024);
                    int size = buffer.Capacity;
                    if (Native.QueryFullProcessImageName(handle, 0, buffer, ref size)) path = buffer.ToString();
                }
                finally
                {
                    Native.CloseHandle(handle);
                }
            }
            ImagePaths[processId] = path;
            return path;
        }

        /// <summary>按 pid 或按可执行文件路径找最大的可见顶层窗口。</summary>
        private static IntPtr LargestVisible(int processId, string imagePath)
        {
            uint self = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            IntPtr best = IntPtr.Zero;
            long bestArea = 0;
            Native.EnumWindowsDelegate callback = delegate(IntPtr hWnd, IntPtr param)
            {
                uint owner;
                Native.GetWindowThreadProcessId(hWnd, out owner);
                if (processId != 0)
                {
                    if (owner != (uint)processId) return true;
                }
                else
                {
                    if (owner == self) return true;
                    string candidate = ImagePath(owner);
                    if (candidate == null || string.Equals(candidate, imagePath, StringComparison.OrdinalIgnoreCase) == false) return true;
                }
                if (!Native.IsWindowVisible(hWnd)) return true;
                if ((Native.GetWindowLong(hWnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return true;

                RECT rect;
                if (!Native.GetWindowRect(hWnd, out rect)) return true;
                long width = rect.Width;
                long height = rect.Height;
                if (width < 160 || height < 120) return true;
                long area = width * height;
                if (area <= bestArea) return true;
                bestArea = area;
                best = hWnd;
                return true;
            };
            Native.EnumWindows(callback, IntPtr.Zero);
            return best;
        }

        /// <summary>
        /// 用 DWM cloaking（DWMWA_CLOAK）把窗口从合成画面里摘掉：不改变 z 序、
        /// 不丢焦点、没有隐藏动画，抓完立刻摘回来。返回 true 表示确实藏住了。
        /// 注意：跨进程调用会被 DWM 拒绝（E_ACCESSDENIED），这个进程是独立子进程，
        /// 所以对宿主窗口通常拿不到权限——保留它，同一个进程里（或未来同进程注入）
        /// 仍然是最干净的做法。
        /// </summary>
        internal static bool SetCloaked(IntPtr hWnd, bool cloaked)
        {
            if (hWnd == IntPtr.Zero || !Native.IsWindow(hWnd)) return false;
            int value = cloaked ? 1 : 0;
            int result = Native.DwmSetWindowAttribute(hWnd, Native.DWMWA_CLOAK, ref value, sizeof(int));
            if (result != 0) return false;
            Native.DwmFlush();
            return true;
        }

        /// <summary>把窗口从画面里挪开的三种手段。</summary>
        internal enum HideMethod
        {
            /// <summary>没藏住。</summary>
            None = 0,
            /// <summary>DWM cloaking（仅同进程可用）。</summary>
            Cloak = 1,
            /// <summary>临时移到虚拟屏幕之外，焦点和 z 序都不动。</summary>
            Offscreen = 2,
            /// <summary>ShowWindow(SW_HIDE) 兜底，会丢焦点。</summary>
            Hide = 3
        }

        /// <summary>藏起宿主窗口并在抓屏后原样还原。</summary>
        internal sealed class Hider
        {
            internal IntPtr Window = IntPtr.Zero;
            internal HideMethod Method = HideMethod.None;

            private RECT _original;
            private bool _wasZoomed;
            private bool _wasIconic;

            /// <summary>
            /// 依次尝试 cloaking → 移到屏幕外 → SW_HIDE。屏幕外搬运是主力：
            /// 不走隐藏动画、不改变激活窗口，所以「窗口下面」的内容和用户看到的
            /// 一致；SW_HIDE 会激活别的窗口，只有在搬运失败时才用。
            /// </summary>
            internal HideMethod Hide(IntPtr hWnd, Rectangle virtualBounds)
            {
                Window = hWnd;
                if (hWnd == IntPtr.Zero || !Native.IsWindow(hWnd)) return HideMethod.None;
                RECT rect;
                if (!Native.GetWindowRect(hWnd, out rect)) return HideMethod.None;
                _original = rect;
                _wasZoomed = Native.IsZoomed(hWnd);
                _wasIconic = Native.IsIconic(hWnd);

                if (SetCloaked(hWnd, true))
                {
                    Method = HideMethod.Cloak;
                    return Method;
                }

                int width = Math.Max(1, rect.Width);
                int height = Math.Max(1, rect.Height);
                int parkX = virtualBounds.Left - width - 200;
                int parkY = virtualBounds.Top;
                bool moved = Native.SetWindowPos(
                    hWnd, IntPtr.Zero, parkX, parkY, 0, 0,
                    Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                Output.Trace("park: hwnd=" + hWnd.ToInt64() + " target=" + parkX + "," + parkY
                    + " size=" + width + "x" + height + " moved=" + moved);
                if (moved)
                {
                    Thread.Sleep(120);
                    RECT parked;
                    bool read = Native.GetWindowRect(hWnd, out parked);
                    bool outside = read && IsOutside(parked, virtualBounds);
                    Output.Trace("park result: read=" + read + " rect=" + parked.Left + "," + parked.Top
                        + "," + parked.Right + "," + parked.Bottom + " outside=" + outside
                        + " virtual=" + virtualBounds);
                    if (outside)
                    {
                        Method = HideMethod.Offscreen;
                        return Method;
                    }
                    // 窗口没挪走（有些程序会自己把位置夹回来），先搬回原位再降级。
                    Native.SetWindowPos(
                        hWnd, IntPtr.Zero, rect.Left, rect.Top, width, height,
                        Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                }

                Native.ShowWindow(hWnd, Native.SW_HIDE);
                Thread.Sleep(80);
                if (!Native.IsWindowVisible(hWnd))
                {
                    Method = HideMethod.Hide;
                    return Method;
                }
                return HideMethod.None;
            }

            /// <summary>还原窗口：位置、尺寸、最大化状态和焦点。</summary>
            internal void Restore()
            {
                if (Window == IntPtr.Zero || !Native.IsWindow(Window)) return;
                switch (Method)
                {
                    case HideMethod.Cloak:
                        SetCloaked(Window, false);
                        break;
                    case HideMethod.Offscreen:
                    {
                        int width = Math.Max(1, _original.Width);
                        int height = Math.Max(1, _original.Height);
                        Native.SetWindowPos(
                            Window, IntPtr.Zero, _original.Left, _original.Top, width, height,
                            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                        Native.DwmFlush();
                        break;
                    }
                    case HideMethod.Hide:
                        Native.ShowWindow(Window, _wasZoomed ? Native.SW_SHOWMAXIMIZED : Native.SW_SHOW);
                        if (_wasIconic) Native.ShowWindow(Window, 6 /* SW_MINIMIZE */);
                        Native.SetForegroundWindow(Window);
                        break;
                }
                Method = HideMethod.None;
            }

            private static bool IsOutside(RECT rect, Rectangle virtualBounds)
            {
                if (rect.Right <= virtualBounds.Left) return true;
                if (rect.Left >= virtualBounds.Right) return true;
                if (rect.Bottom <= virtualBounds.Top) return true;
                if (rect.Top >= virtualBounds.Bottom) return true;
                return false;
            }
        }
    }

    // ========================================================================
    // 框选 overlay
    // ========================================================================

    /// <summary>框选结果。</summary>
    internal sealed class OverlayResult
    {
        internal bool Confirmed;
        internal string Reason = "cancel";
        internal string Message = "";
        internal Rectangle Selection;
    }

    /// <summary>
    /// 覆盖整个虚拟屏幕的无边框置顶窗口：画冻结画面、压暗未选区域、选框、
    /// 尺寸角标和提示条。鼠标拖动框选，Enter 确认，Esc/右键取消。
    /// </summary>
    internal sealed class SnipOverlay
    {
        private const string ClassName = "DshSnipOverlay";
        private const int TimerTimeout = 1;
        private const int TimerForced = 2;
        private const int MinSide = 8;
        /// <summary>准星四条臂的长度（像素）。只画局部，避免整屏重绘。</summary>
        private const int CrosshairArm = 16;
        /// <summary>选区之外要多重绘的边距：边框、角标、阴影都落在这个范围里。</summary>
        private const int DirtyMargin = 48;

        private static Native.WndProcDelegate s_procDelegate;
        private static SnipOverlay s_active;

        private readonly Rectangle _bounds;
        private readonly Bitmap _frozen;
        private readonly Rectangle? _forcedRect;
        private readonly Rectangle _screenOrigin;

        private IntPtr _hwnd;
        private bool _dragging;
        private bool _hasPointer;
        private Point _anchor;
        private Point _pointer;
        private Rectangle _selection;
        private bool _finished;
        private bool _cancelled;
        private string _reason = "cancel";
        private string _message = "";

        /// <summary>冻结画面 + 整屏压暗，只合成一次；每次重绘直接贴它。</summary>
        private readonly Bitmap _dimmed;

        /// <summary>
        /// 两张底图的 GDI 版本（内存 DC + HBITMAP）。重绘时用 BitBlt 逐块 1:1 拷贝，
        /// 比 GDI+ 的 DrawImage 快一个数量级——整屏一次 DrawImage 要 15ms 以上，
        /// BitBlt 一小块只要零点几毫秒。
        /// </summary>
        private IntPtr _dimDc = IntPtr.Zero;
        private IntPtr _dimBitmap = IntPtr.Zero;
        private IntPtr _frozenDc = IntPtr.Zero;
        private IntPtr _frozenBitmap = IntPtr.Zero;
        /// <summary>GDI 画框用的画刷：白色（外框/角点）与品牌蓝（内框）。</summary>
        private IntPtr _brushWhite = IntPtr.Zero;
        private IntPtr _brushBlue = IntPtr.Zero;
        private readonly List<Rectangle> _dirty = new List<Rectangle>();
        private static long s_paintTicks;
        private static int s_paintCount;
        private static long s_blitTicks;
        private static long s_vectorTicks;
        private static long s_blitArea;
        private static long s_borderTicks;
        private static long s_badgeTicks;
        private static long s_crossTicks;
        private static long s_hintTicks;
        /// <summary>DSH_SCREENSHOT_DEBUG=1 时在退出前打印重绘耗时（排查闪烁用）。</summary>
        private static readonly bool s_profile = Environment.GetEnvironmentVariable("DSH_SCREENSHOT_DEBUG") == "1";

        /// <summary>上一次真正画到屏幕上的状态，用来算「只重绘变化区域」。</summary>
        private Rectangle _paintedSelection = Rectangle.Empty;
        private bool _paintedHasPointer;
        private Point _paintedPointer;

        private readonly Font _badgeFont = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Font _hintFont = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Pen _crossPen = new Pen(Color.FromArgb(150, 255, 255, 255), 1f);
        private readonly Brush _badgeBrush = new SolidBrush(Color.FromArgb(240, 24, 24, 27));
        private readonly Brush _badgeText = new SolidBrush(Color.FromArgb(255, 255, 255, 255));

        /// <summary>底部提示条的位置是固定的，提前算好，别每帧 MeasureString。</summary>
        private readonly string _hintText;
        private readonly RectangleF _hintBadge;

        /// <summary>尺寸角标的固定大小（按最宽的数字量一次），避免每帧量文本。</summary>
        private readonly SizeF _badgeSize;

        internal SnipOverlay(Rectangle virtualBounds, Bitmap frozen, Rectangle? forcedRect)
        {
            _bounds = virtualBounds;
            _frozen = frozen;
            _forcedRect = forcedRect;
            _screenOrigin = virtualBounds;

            // 先把「冻结画面 + 压暗」合成成一张底图：拖动时只需要把这张图按无效
            // 区域贴回去，再把选框内部换成未压暗的原图，省掉每帧几十 MB 的重画。
            _dimmed = new Bitmap(frozen.Width, frozen.Height, PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(_dimmed))
            {
                graphics.DrawImageUnscaled(frozen, 0, 0);
                // 提示条的位置是常量，顺手在这里量出来。
                _hintText = IsChineseUi()
                    ? "拖动框选区域 · Enter 确认 · Esc 取消"
                    : "Drag to select · Enter confirms · Esc cancels";
                SizeF measured = graphics.MeasureString(_hintText, _hintFont);
                float hintWidth = measured.Width + 20f;
                float hintHeight = measured.Height + 12f;
                float hintX = (_bounds.Width - hintWidth) / 2f;
                float hintY = _bounds.Height - hintHeight - 36f;
                if (hintY < 4) hintY = 4;
                _hintBadge = new RectangleF(hintX, hintY, hintWidth, hintHeight);
                SizeF widest = graphics.MeasureString("88888 × 88888", _badgeFont);
                _badgeSize = new SizeF(widest.Width + 7f * 2, widest.Height + 4f * 2);
                // 注意：这里必须是默认的 SourceOver，半透明黑要「混合」到冻结图上，
                // 用 SourceCopy 会直接把像素换成半透明黑，出图就透明了。
                using (SolidBrush dim = new SolidBrush(Color.FromArgb(125, 0, 0, 0)))
                {
                    graphics.FillRectangle(dim, 0, 0, _dimmed.Width, _dimmed.Height);
                }
            }

            // 两张图的 GDI 副本，供重绘时 BitBlt 用。
            _dimBitmap = _dimmed.GetHbitmap();
            _dimDc = Native.CreateCompatibleDC(IntPtr.Zero);
            if (_dimDc != IntPtr.Zero && _dimBitmap != IntPtr.Zero) Native.SelectObject(_dimDc, _dimBitmap);
            _frozenBitmap = frozen.GetHbitmap();
            _frozenDc = Native.CreateCompatibleDC(IntPtr.Zero);
            if (_frozenDc != IntPtr.Zero && _frozenBitmap != IntPtr.Zero) Native.SelectObject(_frozenDc, _frozenBitmap);

            // COLORREF 是 0x00BBGGRR（不是 RGB）。
            _brushWhite = Native.CreateSolidBrush(0x00FFFFFF);
            _brushBlue = Native.CreateSolidBrush(0x00FF844C);
        }

        /// <summary>显示 overlay 并阻塞到用户确认 / 取消 / 超时。</summary>
        /// <param name="timeoutMs">超时。</param>
        /// <param name="afterShown">
        /// 首帧画完后的回调。用来在这个时刻把隐藏起来的宿主窗口放回去：overlay
        /// 已经盖住整屏，窗口在它后面还原，用户看不到「窗口先闪回来再被盖住」。
        /// </param>
        internal OverlayResult Run(int timeoutMs, Action afterShown)
        {
            s_active = this;
            try
            {
                RegisterWindowClass();
                _hwnd = Native.CreateWindowEx(
                    Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW,
                    ClassName,
                    "dsh-snip",
                    Native.WS_POPUP | Native.WS_VISIBLE,
                    _bounds.X,
                    _bounds.Y,
                    _bounds.Width,
                    _bounds.Height,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    Native.GetModuleHandle(null),
                    IntPtr.Zero);
                if (_hwnd == IntPtr.Zero)
                {
                    int code = Marshal.GetLastWin32Error();
                    throw new InvalidOperationException("CreateWindowEx 失败：" + code.ToString(CultureInfo.InvariantCulture));
                }

                Native.SetWindowPos(
                    _hwnd, Native.HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height,
                    Native.SWP_SHOWWINDOW);
                Native.ShowWindow(_hwnd, Native.SW_SHOW);
                // 抢一下前台：Esc / Enter 只有在窗口聚焦时才收得到。
                Native.SetForegroundWindow(_hwnd);
                Native.SetActiveWindow(_hwnd);
                Native.SetFocus(_hwnd);
                Native.InvalidateRect(_hwnd, IntPtr.Zero, false);
                // 同步画完第一帧，再让调用方还原宿主窗口。
                Native.UpdateWindow(_hwnd);
                if (afterShown != null) afterShown();

                Native.SetTimer(_hwnd, new IntPtr(TimerTimeout), (uint)Math.Max(5000, timeoutMs), IntPtr.Zero);
                if (_forcedRect.HasValue)
                {
                    Native.SetTimer(_hwnd, new IntPtr(TimerForced), 320, IntPtr.Zero);
                }

                MSG message;
                while (Native.GetMessage(out message, IntPtr.Zero, 0, 0) > 0)
                {
                    Native.TranslateMessage(ref message);
                    Native.DispatchMessage(ref message);
                }

                OverlayResult result = new OverlayResult();
                result.Confirmed = !_cancelled && _selection.Width >= MinSide && _selection.Height >= MinSide;
                result.Reason = result.Confirmed ? "ok" : _reason;
                result.Message = _message;
                result.Selection = _selection;
                return result;
            }
            finally
            {
                s_active = null;
                if (_hwnd != IntPtr.Zero) FinishWindow();
                if (s_profile && s_paintCount > 0)
                {
                    double totalMs = s_paintTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    Output.Trace("paint: " + s_paintCount.ToString(CultureInfo.InvariantCulture) + " frames, "
                        + totalMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms total, "
                        + (totalMs / s_paintCount).ToString("0.00", CultureInfo.InvariantCulture) + " ms/frame"
                        + ", blit " + (s_blitTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("0.0", CultureInfo.InvariantCulture) + " ms"
                        + ", vector " + (s_vectorTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("0.0", CultureInfo.InvariantCulture) + " ms"
                        + ", area/frame " + ((s_blitArea / Math.Max(1, s_paintCount)) / 1000).ToString(CultureInfo.InvariantCulture) + "k px");
                    double freq = System.Diagnostics.Stopwatch.Frequency;
                    Output.Trace("  border " + (s_borderTicks * 1000.0 / freq).ToString("0.0", CultureInfo.InvariantCulture)
                        + " ms, badge " + (s_badgeTicks * 1000.0 / freq).ToString("0.0", CultureInfo.InvariantCulture)
                        + " ms, cross " + (s_crossTicks * 1000.0 / freq).ToString("0.0", CultureInfo.InvariantCulture)
                        + " ms, hint " + (s_hintTicks * 1000.0 / freq).ToString("0.0", CultureInfo.InvariantCulture) + " ms");
                }
                if (_dimDc != IntPtr.Zero) Native.DeleteDC(_dimDc);
                if (_dimBitmap != IntPtr.Zero) Native.DeleteObject(_dimBitmap);
                if (_frozenDc != IntPtr.Zero) Native.DeleteDC(_frozenDc);
                if (_frozenBitmap != IntPtr.Zero) Native.DeleteObject(_frozenBitmap);
                _badgeFont.Dispose();
                _hintFont.Dispose();
                _dimmed.Dispose();
                if (_brushWhite != IntPtr.Zero) Native.DeleteObject(_brushWhite);
                if (_brushBlue != IntPtr.Zero) Native.DeleteObject(_brushBlue);
                _crossPen.Dispose();
                _badgeBrush.Dispose();
                _badgeText.Dispose();
            }
        }

        // ---- 窗口类 ----

        private static void RegisterWindowClass()
        {
            if (s_procDelegate != null) return;
            s_procDelegate = WindowProc;
            WNDCLASSEX windowClass = new WNDCLASSEX();
            windowClass.cbSize = Marshal.SizeOf(typeof(WNDCLASSEX));
            windowClass.style = 0;
            windowClass.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_procDelegate);
            windowClass.hInstance = Native.GetModuleHandle(null);
            windowClass.hCursor = Native.LoadCursor(IntPtr.Zero, new IntPtr(Native.IDC_CROSS));
            windowClass.hbrBackground = IntPtr.Zero;
            windowClass.lpszClassName = ClassName;
            windowClass.lpszMenuName = null;
            ushort atom = Native.RegisterClassEx(ref windowClass);
            if (atom == 0)
            {
                int code = Marshal.GetLastWin32Error();
                // 类已注册（重复创建）时也继续，只有真正的失败才抛。
                if (code != 1410) throw new InvalidOperationException("RegisterClassEx 失败：" + code.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static IntPtr WindowProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
        {
            SnipOverlay overlay = s_active;
            if (overlay != null && overlay._hwnd == hWnd)
            {
                switch (message)
                {
                    case Native.WM_PAINT:
                    {
                        PAINTSTRUCT paint;
                        IntPtr hdc = Native.BeginPaint(hWnd, out paint);
                        try
                        {
                            overlay.Paint(hdc, paint.rcPaint);
                        }
                        finally
                        {
                            Native.EndPaint(hWnd, ref paint);
                        }
                        return IntPtr.Zero;
                    }
                    case Native.WM_ERASEBKGND:
                        return new IntPtr(1);
                    case Native.WM_SETCURSOR:
                        Native.SetCursor(Native.LoadCursor(IntPtr.Zero, new IntPtr(Native.IDC_CROSS)));
                        return new IntPtr(1);
                    case Native.WM_MOUSEMOVE:
                        overlay.OnMouseMove(LowWord(lParam), HighWord(lParam));
                        return IntPtr.Zero;
                    case Native.WM_LBUTTONDOWN:
                        overlay.OnLeftDown(LowWord(lParam), HighWord(lParam));
                        return IntPtr.Zero;
                    case Native.WM_LBUTTONUP:
                        overlay.OnLeftUp(LowWord(lParam), HighWord(lParam));
                        return IntPtr.Zero;
                    case Native.WM_RBUTTONDOWN:
                        overlay.Cancel("cancel", "");
                        return IntPtr.Zero;
                    case Native.WM_KEYDOWN:
                    case Native.WM_SYSKEYDOWN:
                        overlay.OnKeyDown((int)wParam.ToInt64());
                        return IntPtr.Zero;
                    case Native.WM_TIMER:
                        if (wParam.ToInt64() == TimerTimeout)
                        {
                            overlay.Cancel("timeout", "框选超时，已取消。");
                        }
                        else if (wParam.ToInt64() == TimerForced)
                        {
                            overlay.ConfirmForced();
                        }
                        return IntPtr.Zero;
                    case Native.WM_DISPLAYCHANGE:
                        overlay.Cancel("cancel", "显示器布局变化，已取消。");
                        return IntPtr.Zero;
                    case Native.WM_DESTROY:
                        Native.PostQuitMessage(0);
                        return IntPtr.Zero;
                }
            }
            return Native.DefWindowProc(hWnd, message, wParam, lParam);
        }

        // ---- 交互 ----

        private void OnMouseMove(int x, int y)
        {
            _pointer = new Point(x, y);
            _hasPointer = true;
            if (_dragging)
            {
                UpdateSelection(x, y);
            }
            RepaintDirty();
        }

        private void OnLeftDown(int x, int y)
        {
            if (_finished) return;
            _dragging = true;
            _anchor = new Point(x, y);
            _selection = Rectangle.Empty;
            Native.SetCapture(_hwnd);
            RepaintDirty();
        }

        private void OnLeftUp(int x, int y)
        {
            if (!_dragging) return;
            _dragging = false;
            Native.ReleaseCapture();
            UpdateSelection(x, y);
            if (_selection.Width >= MinSide && _selection.Height >= MinSide)
            {
                Confirm();
            }
            else
            {
                // 小于 8×8：当作误触，留在框选状态等下一次拖动。
                RepaintDirty();
            }
        }

        private void OnKeyDown(int key)
        {
            if (_finished) return;
            if (key == Native.VK_ESCAPE)
            {
                Cancel("cancel", "");
            }
            else if (key == Native.VK_RETURN)
            {
                if (CurrentSelection().Width >= MinSide && CurrentSelection().Height >= MinSide)
                {
                    Confirm();
                }
            }
        }

        private void UpdateSelection(int x, int y)
        {
            int left = Math.Min(_anchor.X, x);
            int top = Math.Min(_anchor.Y, y);
            int width = Math.Abs(x - _anchor.X);
            int height = Math.Abs(y - _anchor.Y);
            _selection = new Rectangle(left, top, width, height);
        }

        private Rectangle CurrentSelection()
        {
            if (_selection.Width >= 1 && _selection.Height >= 1) return _selection;
            if (_dragging && _hasPointer) return _selection;
            return Rectangle.Empty;
        }

        private void Confirm()
        {
            Rectangle selection = Clamp(CurrentSelection());
            if (selection.Width < MinSide || selection.Height < MinSide) return;
            _selection = selection;
            _finished = true;
            FinishWindow();
        }

        private void ConfirmForced()
        {
            if (!_forcedRect.HasValue || _finished) return;
            // --rect 用绝对屏幕坐标（就是 GetWindowRect 给的那套），冻结图用的是
            // 虚拟屏幕局部坐标，这里换一次。
            Rectangle absolute = _forcedRect.Value;
            Rectangle local = new Rectangle(
                absolute.X - _screenOrigin.X,
                absolute.Y - _screenOrigin.Y,
                absolute.Width,
                absolute.Height);
            Rectangle selection = Clamp(local);
            if (selection.Width < MinSide || selection.Height < MinSide)
            {
                _cancelled = true;
                _reason = "usage";
                _message = "--rect 选区不在屏幕内，或小于 " + MinSide.ToString(CultureInfo.InvariantCulture) + " 像素。";
                _finished = true;
                FinishWindow();
                return;
            }
            _selection = selection;
            _finished = true;
            FinishWindow();
        }

        private void Cancel(string reason, string message)
        {
            if (_finished) return;
            _cancelled = true;
            _reason = reason;
            _message = message ?? "";
            _finished = true;
            FinishWindow();
        }

        private void FinishWindow()
        {
            if (_hwnd == IntPtr.Zero) return;
            Native.KillTimer(_hwnd, new IntPtr(TimerTimeout));
            Native.KillTimer(_hwnd, new IntPtr(TimerForced));
            Native.ReleaseCapture();
            Native.ShowWindow(_hwnd, Native.SW_HIDE);
            Native.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        private Rectangle Clamp(Rectangle rect)
        {
            Rectangle bounds = new Rectangle(0, 0, _bounds.Width, _bounds.Height);
            int left = Math.Max(0, Math.Min(rect.Left, bounds.Right));
            int top = Math.Max(0, Math.Min(rect.Top, bounds.Bottom));
            int right = Math.Max(left, Math.Min(rect.Right, bounds.Right));
            int bottom = Math.Max(top, Math.Min(rect.Bottom, bounds.Bottom));
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        private static int LowWord(IntPtr value)
        {
            return (short)((long)value & 0xFFFF);
        }

        private static int HighWord(IntPtr value)
        {
            return (short)(((long)value >> 16) & 0xFFFF);
        }

        // ---- 绘制 ----

        /// <summary>
        /// 只重绘「变化过」的区域。整屏每帧重画 3440×2520 的冻结图，GDI+ 一次要
        /// 15ms 以上，拖动时会明显闪烁/撕裂；这里按「选区外扩 + 十字线细带」精确
        /// invalidate，配合预合成的压暗底图，单帧只剩几小块。
        /// </summary>
        private void RepaintDirty()
        {
            Rectangle previous = Inflate(_paintedSelection, DirtyMargin);
            Rectangle current = Inflate(CurrentSelection(), DirtyMargin);
            // 只画「新旧选区之间差出来的条带」，而不是整个选区：拖动一个角的时候
            // 通常只有两条窄带需要重画，单帧从 13ms 降到 1ms 以下。
            foreach (Rectangle band in Difference(previous, current)) Invalidate(band);
            foreach (Rectangle band in Difference(current, previous)) Invalidate(band);
            // 角标里的数字会变，位置也跟着选区走，单独补两处。
            Invalidate(Rectangle.Round(Inflate(Rectangle.Round(SizeBadgeRect(_paintedSelection)), 6)));
            Invalidate(Rectangle.Round(Inflate(Rectangle.Round(SizeBadgeRect(CurrentSelection())), 6)));
            if (_paintedHasPointer) InvalidateCrosshair(_paintedPointer);
            if (_hasPointer) InvalidateCrosshair(_pointer);
        }

        /// <summary>返回 outer 里没有被 inner 覆盖的部分，最多四条边带。</summary>
        private static IEnumerable<Rectangle> Difference(Rectangle outer, Rectangle inner)
        {
            if (outer.Width <= 0 || outer.Height <= 0) yield break;
            if (inner.Width <= 0 || inner.Height <= 0)
            {
                yield return outer;
                yield break;
            }
            Rectangle overlap = Rectangle.Intersect(outer, inner);
            if (overlap.Width <= 0 || overlap.Height <= 0)
            {
                yield return outer;
                yield break;
            }
            if (overlap.Top > outer.Top) yield return Rectangle.FromLTRB(outer.Left, outer.Top, outer.Right, overlap.Top);
            if (overlap.Bottom < outer.Bottom) yield return Rectangle.FromLTRB(outer.Left, overlap.Bottom, outer.Right, outer.Bottom);
            if (overlap.Left > outer.Left) yield return Rectangle.FromLTRB(outer.Left, overlap.Top, overlap.Left, overlap.Bottom);
            if (overlap.Right < outer.Right) yield return Rectangle.FromLTRB(overlap.Right, overlap.Top, outer.Right, overlap.Bottom);
        }

        private static Rectangle Inflate(Rectangle rect, int margin)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return Rectangle.Empty;
            return Rectangle.FromLTRB(rect.Left - margin, rect.Top - margin, rect.Right + margin, rect.Bottom + margin);
        }

        private static Rectangle Union(Rectangle first, Rectangle second)
        {
            if (first.Width <= 0 || first.Height <= 0) return second;
            if (second.Width <= 0 || second.Height <= 0) return first;
            return Rectangle.Union(first, second);
        }

        /// <summary>十字线是「整行 + 整列」的两条细带，只需重画带子本身。</summary>
        private void InvalidateCrosshair(Point point)
        {
            Invalidate(new Rectangle(point.X - CrosshairArm, point.Y - CrosshairArm, CrosshairArm * 2, CrosshairArm * 2));
        }

        private void Invalidate(Rectangle rect)
        {
            if (_hwnd == IntPtr.Zero) return;
            Rectangle clipped = Rectangle.Intersect(rect, new Rectangle(0, 0, _bounds.Width, _bounds.Height));
            if (clipped.Width <= 0 || clipped.Height <= 0) return;
            _dirty.Add(clipped);
            RECT native;
            native.Left = clipped.Left;
            native.Top = clipped.Top;
            native.Right = clipped.Right;
            native.Bottom = clipped.Bottom;
            Native.InvalidateRect(_hwnd, ref native, false);
        }

        private void Paint(IntPtr hdc, RECT paint)
        {
            long startedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            Rectangle bounds = new Rectangle(0, 0, _bounds.Width, _bounds.Height);
            Rectangle bbox = Rectangle.Intersect(
                Rectangle.FromLTRB(paint.Left, paint.Top, paint.Right, paint.Bottom),
                bounds);
            if (bbox.Width <= 0 || bbox.Height <= 0) return;

            // 用自己记录的脏矩形逐块画：系统给的 rcPaint 只是它们的包围盒，
            // 按包围盒拷贝会退化回「每次整屏重绘」。
            List<Rectangle> regions = new List<Rectangle>();
            foreach (Rectangle rect in _dirty)
            {
                Rectangle clipped = Rectangle.Intersect(rect, bbox);
                if (clipped.Width > 0 && clipped.Height > 0) regions.Add(clipped);
            }
            _dirty.Clear();
            if (regions.Count == 0) regions.Add(bbox);

            Rectangle selection = CurrentSelection();

            // 第一遍：纯 GDI 把两张位图的对应区域贴上去（不经过 GDI+，快且不会
            // 和后面的矢量绘制交错）。
            long blitStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (Rectangle region in regions)
            {
                s_blitArea += (long)region.Width * region.Height;
                if (_dimDc != IntPtr.Zero)
                {
                    Native.BitBlt(hdc, region.X, region.Y, region.Width, region.Height,
                        _dimDc, region.X, region.Y, Native.SRCCOPY);
                }
                if (selection.Width >= 1 && selection.Height >= 1 && _frozenDc != IntPtr.Zero)
                {
                    Rectangle inside = Rectangle.Intersect(selection, region);
                    if (inside.Width > 0 && inside.Height > 0)
                    {
                        Native.BitBlt(hdc, inside.X, inside.Y, inside.Width, inside.Height,
                            _frozenDc, inside.X, inside.Y, Native.SRCCOPY);
                    }
                }
            }
            long blitDone = System.Diagnostics.Stopwatch.GetTimestamp();

            // 第二遍：边框、角标、准星、提示条（GDI+，区域都很小）。
            using (Graphics graphics = Graphics.FromHdc(hdc))
            {
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphics.PixelOffsetMode = PixelOffsetMode.HighSpeed;

                foreach (Rectangle region in regions)
                {
                    if (selection.Width >= 1 && selection.Height >= 1)
                    {
                        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        DrawBorder(hdc, selection, region);
                        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                        DrawSizeBadge(graphics, selection, region);
                        long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
                        s_borderTicks += t1 - t0;
                        s_badgeTicks += t2 - t1;
                    }
                    long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
                    DrawCrosshair(graphics, region);
                    long t4 = System.Diagnostics.Stopwatch.GetTimestamp();
                    DrawHint(graphics, region);
                    long t5 = System.Diagnostics.Stopwatch.GetTimestamp();
                    s_crossTicks += t4 - t3;
                    s_hintTicks += t5 - t4;
                }
            }
            s_blitTicks += blitDone - blitStarted;
            s_vectorTicks += System.Diagnostics.Stopwatch.GetTimestamp() - blitDone;

            // 记住这一帧画了什么，下一次只重绘差异。
            _paintedSelection = selection;
            _paintedHasPointer = _hasPointer;
            _paintedPointer = _pointer;
            s_paintTicks += System.Diagnostics.Stopwatch.GetTimestamp() - startedTicks;
            s_paintCount++;
        }

        /// <summary>
        /// 选框边框（1px 白外框 + 2px 蓝内框 + 四角白点）。
        ///
        /// 刻意用 GDI 的 FrameRect/FillRect，不用 GDI+ 的 DrawRectangle：GDI+ 给大矩形
        /// 描抗锯齿边时会按整个包围盒建覆盖缓冲，2800×1640 的选框单这一步就 16ms/帧，
        /// 拖动时画面就是一段段刷出来的（看起来像闪烁）。GDI 画几条一像素边几乎不花时间。
        /// </summary>
        private void DrawBorder(IntPtr hdc, Rectangle selection, Rectangle clip)
        {
            if (Rectangle.Intersect(Inflate(selection, 8), clip).Width <= 0) return;
            if (_brushWhite == IntPtr.Zero || _brushBlue == IntPtr.Zero) return;

            RECT outer = ToRect(Rectangle.FromLTRB(selection.Left - 1, selection.Top - 1, selection.Right + 1, selection.Bottom + 1));
            Native.FrameRect(hdc, ref outer, _brushWhite);

            RECT inner = ToRect(selection);
            Native.FrameRect(hdc, ref inner, _brushBlue);
            if (selection.Width > 2 && selection.Height > 2)
            {
                RECT inner2 = ToRect(Rectangle.FromLTRB(selection.Left + 1, selection.Top + 1, selection.Right - 1, selection.Bottom - 1));
                Native.FrameRect(hdc, ref inner2, _brushBlue);
            }

            // 四角 4px 白点：边框压到深色内容上也看得见。
            const int size = 4;
            FillHandle(hdc, new Rectangle(selection.Left - size / 2, selection.Top - size / 2, size, size));
            FillHandle(hdc, new Rectangle(selection.Right - size / 2, selection.Top - size / 2, size, size));
            FillHandle(hdc, new Rectangle(selection.Left - size / 2, selection.Bottom - size / 2, size, size));
            FillHandle(hdc, new Rectangle(selection.Right - size / 2, selection.Bottom - size / 2, size, size));
        }

        private void FillHandle(IntPtr hdc, Rectangle rect)
        {
            RECT native = ToRect(rect);
            Native.FillRect(hdc, ref native, _brushWhite);
        }

        private static RECT ToRect(Rectangle rect)
        {
            RECT native;
            native.Left = rect.Left;
            native.Top = rect.Top;
            native.Right = rect.Right;
            native.Bottom = rect.Bottom;
            return native;
        }

        /// <summary>尺寸角标的位置与尺寸（大小固定，无需每次量文本）。</summary>
        private RectangleF SizeBadgeRect(Rectangle selection)
        {
            if (selection.Width < 1 || selection.Height < 1) return RectangleF.Empty;
            float width = _badgeSize.Width;
            float height = _badgeSize.Height;
            float x = selection.Left;
            float y = selection.Top - height - 6;
            if (y < 4) y = selection.Bottom + 6;
            if (y + height > _bounds.Height - 4) y = Math.Max(4, selection.Top + 6);
            x = Math.Max(4, Math.Min(x, _bounds.Width - width - 4));
            return new RectangleF(x, y, width, height);
        }

        /// <summary>选框左上/左下的「宽 × 高」角标。</summary>
        private void DrawSizeBadge(Graphics graphics, Rectangle selection, Rectangle clip)
        {
            RectangleF badge = SizeBadgeRect(selection);
            if (badge.Width <= 0) return;
            if (Rectangle.Intersect(Rectangle.Round(badge), clip).Width <= 0) return;
            using (GraphicsPath path = RoundedRect(badge, 6f))
            {
                graphics.FillPath(_badgeBrush, path);
            }
            string text = selection.Width.ToString(CultureInfo.InvariantCulture)
                + " × "
                + selection.Height.ToString(CultureInfo.InvariantCulture);
            graphics.DrawString(text, _badgeFont, _badgeText, badge.X + 7f, badge.Y + 4f);
        }

        /// <summary>未拖动时画十字线，方便对准起点。</summary>
        private void DrawCrosshair(Graphics graphics, Rectangle clip)
        {
            if (!_hasPointer || _dragging) return;
            Rectangle area = new Rectangle(_pointer.X - CrosshairArm, _pointer.Y - CrosshairArm, CrosshairArm * 2, CrosshairArm * 2);
            if (Rectangle.Intersect(area, clip).Width <= 0) return;
            graphics.DrawLine(_crossPen, _pointer.X - CrosshairArm, _pointer.Y, _pointer.X - 4, _pointer.Y);
            graphics.DrawLine(_crossPen, _pointer.X + 4, _pointer.Y, _pointer.X + CrosshairArm, _pointer.Y);
            graphics.DrawLine(_crossPen, _pointer.X, _pointer.Y - CrosshairArm, _pointer.X, _pointer.Y - 4);
            graphics.DrawLine(_crossPen, _pointer.X, _pointer.Y + 4, _pointer.X, _pointer.Y + CrosshairArm);
        }

        /// <summary>屏幕底部居中的操作提示。</summary>
        private void DrawHint(Graphics graphics, Rectangle clip)
        {
            if (Rectangle.Intersect(Rectangle.Round(_hintBadge), clip).Width <= 0) return;
            using (GraphicsPath path = RoundedRect(_hintBadge, 8f))
            {
                using (SolidBrush brush = new SolidBrush(Color.FromArgb(215, 24, 24, 27)))
                {
                    graphics.FillPath(brush, path);
                }
            }
            graphics.DrawString(_hintText, _hintFont, _badgeText, _hintBadge.X + 10f, _hintBadge.Y + 6f);
        }

        private static bool IsChineseUi()
        {
            string culture = CultureInfo.CurrentUICulture.Name;
            return culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        }

        private static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float diameter = radius * 2f;
            path.AddArc(rect.X, rect.Y, diameter, diameter, 180f, 90f);
            path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270f, 90f);
            path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }

    // ========================================================================
    // 命令行
    // ========================================================================

    /// <summary>插件入口：解析子命令与参数。</summary>
    internal static class Program
    {
        private const int DefaultTimeoutMs = 300000;

        [STAThread]
        private static int Main(string[] args)
        {
            EnableDpiAwareness();
            string command = args.Length > 0 ? args[0] : "";
            try
            {
                if (command == "version") return RunVersion();
                if (command == "freeze") return RunFreeze(args);
                if (command == "crop") return RunCrop(args);
                if (command == "capture") return RunCapture(args);
                if (command == "window") return RunWindow(args);
                return Usage();
            }
            catch (Exception error)
            {
                Output.Trace(error.ToString());
                return Output.Fail("failed", error.Message);
            }
        }

        /// <summary>PerMonitorV2：坐标和抓屏都用物理像素，缩放屏上也不会糊。</summary>
        private static void EnableDpiAwareness()
        {
            try
            {
                Native.SetProcessDpiAwarenessContext(new IntPtr(-4));
                return;
            }
            catch
            {
                // Win10 1703 以下没有这个 API。
            }
            try
            {
                Native.SetProcessDpiAwareness(2);
                return;
            }
            catch
            {
                // Win8.1 以下没有 shcore。
            }
            try
            {
                Native.SetProcessDPIAware();
            }
            catch
            {
                // 实在不行就按系统虚拟化坐标跑。
            }
        }

        private static int Usage()
        {
            Output.Trace("usage: dsh-snip <capture|freeze|crop|version> [options]");
            return Output.Fail("usage", "unexpected or missing arguments");
        }

        private static int RunVersion()
        {
            Output.Emit("{\"ok\":true,\"version\":" + Output.Str("1.0.0")
                + ",\"tool\":" + Output.Str("dsh-snip")
                + ",\"platform\":" + Output.Str("win32")
                + ",\"arch\":" + Output.Str(Environment.Is64BitProcess ? "x64" : "x86")
                + ",\"dotnet\":" + Output.Str(Environment.Version.ToString())
                + "}");
            return Output.Ok;
        }

        /// <summary>
        /// 诊断用：报告某个进程主窗口的位置与状态。宿主半边和冒烟测试都靠它
        /// 确认「hide 模式到底找到的是哪个窗口」。
        /// </summary>
        private static int RunWindow(string[] args)
        {
            int pid = ArgInt(args, "--pid") ?? System.Diagnostics.Process.GetCurrentProcess().Id;
            IntPtr hWnd = HostWindow.LargestWindowForProcess(pid);
            if (hWnd == IntPtr.Zero) return Output.Fail("no-window", "没有找到该进程的可见顶层窗口。");
            RECT rect;
            if (!Native.GetWindowRect(hWnd, out rect)) return Output.Fail("no-window", "GetWindowRect 失败。");
            Output.Emit("{\"ok\":true"
                + ",\"windowID\":" + Output.Num(hWnd.ToInt64())
                + ",\"title\":" + Output.Str("")
                + ",\"x\":" + Output.Num(rect.Left)
                + ",\"y\":" + Output.Num(rect.Top)
                + ",\"width\":" + Output.Num(rect.Width)
                + ",\"height\":" + Output.Num(rect.Height)
                + ",\"maximized\":" + (Native.IsZoomed(hWnd) ? "true" : "false")
                + ",\"minimized\":" + (Native.IsIconic(hWnd) ? "true" : "false")
                + "}");
            return Output.Ok;
        }

        private static int RunFreeze(string[] args)
        {
            string outPath = ArgValue(args, "--out");
            if (string.IsNullOrEmpty(outPath)) return Usage();
            VirtualScreen screen = VirtualScreen.Read();
            using (Bitmap image = ScreenCapture.CaptureVirtualScreen(screen.Bounds))
            {
                SavePng(image, outPath);
                Output.Emit("{\"ok\":true,\"path\":" + Output.Str(outPath)
                    + ",\"width\":" + Output.Num(image.Width)
                    + ",\"height\":" + Output.Num(image.Height)
                    + ",\"scale\":1}");
            }
            return Output.Ok;
        }

        private static int RunCrop(string[] args)
        {
            string outPath = ArgValue(args, "--out");
            if (string.IsNullOrEmpty(outPath)) return Usage();
            Rectangle? rect = ParseRect(ArgValue(args, "--rect"));
            if (!rect.HasValue) return Usage();
            VirtualScreen screen = VirtualScreen.Read();
            using (Bitmap image = ScreenCapture.CaptureVirtualScreen(screen.Bounds))
            {
                Rectangle absolute = rect.Value;
                Rectangle local = new Rectangle(
                    absolute.X - screen.Bounds.X,
                    absolute.Y - screen.Bounds.Y,
                    absolute.Width,
                    absolute.Height);
                Rectangle selection = ClampTo(image, local);
                if (selection.Width < 1 || selection.Height < 1) return Output.Fail("empty", "选区为空。");
                using (Bitmap cropped = image.Clone(selection, PixelFormat.Format32bppArgb))
                {
                    SavePng(cropped, outPath);
                    Output.Emit("{\"ok\":true,\"path\":" + Output.Str(outPath)
                        + ",\"width\":" + Output.Num(cropped.Width)
                        + ",\"height\":" + Output.Num(cropped.Height)
                        + ",\"scale\":1}");
                }
            }
            return Output.Ok;
        }

        private static int RunCapture(string[] args)
        {
            string outPath = ArgValue(args, "--out");
            if (string.IsNullOrEmpty(outPath)) return Usage();
            string modeArgument = ArgValue(args, "--mode");
            bool hideMode = string.Equals(modeArgument, "hide", StringComparison.OrdinalIgnoreCase);
            string mode = hideMode ? "hide" : "keep";
            int pid = ArgInt(args, "--pid") ?? System.Diagnostics.Process.GetCurrentProcess().Id;
            int timeoutMs = ArgInt(args, "--timeout-ms") ?? DefaultTimeoutMs;
            Rectangle? forcedRect = ParseRect(ArgValue(args, "--rect"));

            // 宿主窗口始终找一次：hide 模式要把它从画面里摘掉，两种模式结束时都把
            // 焦点还回去，用户可以直接接着打字。
            IntPtr hostWindow = HostWindow.LargestWindowForProcess(pid);
            VirtualScreen screen = VirtualScreen.Read();
            HostWindow.Hider hider = new HostWindow.Hider();
            HostWindow.HideMethod method = HostWindow.HideMethod.None;
            bool hidden = false;
            if (hideMode)
            {
                method = hider.Hide(hostWindow, screen.Bounds);
                hidden = method != HostWindow.HideMethod.None;
                Output.Emit("{\"event\":\"host-hidden\",\"hidden\":" + (hidden ? "true" : "false")
                    + ",\"method\":" + Output.Str(MethodName(method))
                    + ",\"windowID\":" + Output.Num(hostWindow.ToInt64()) + "}");
            }

            Bitmap frozen = null;
            bool restored = false;
            Action restoreHost = delegate
            {
                // 还原宿主窗口。正常路径下由 overlay 在首帧画完之后调用，这样窗口
                // 是在已经盖满屏幕的冻结画面「后面」回来的，用户看不到它闪一下。
                if (hidden && !restored)
                {
                    restored = true;
                    hider.Restore();
                }
            };
            try
            {
                try
                {
                    DateTime started = DateTime.UtcNow;
                    frozen = ScreenCapture.CaptureVirtualScreen(screen.Bounds);
                    long captureMs = (long)(DateTime.UtcNow - started).TotalMilliseconds;
                    Output.Emit("{\"event\":\"capture\",\"mode\":" + Output.Str(mode)
                        + ",\"captureMs\":" + Output.Num(captureMs) + "}");
                }
                catch
                {
                    restoreHost();
                    throw;
                }

                SnipOverlay overlay = new SnipOverlay(screen.Bounds, frozen, forcedRect);
                Output.Emit("{\"event\":\"overlays-ready\",\"displays\":" + Output.Num(ScreenCapture.MonitorCount()) + "}");
                OverlayResult result = overlay.Run(timeoutMs, restoreHost);

                if (!result.Confirmed)
                {
                    string reason = result.Reason;
                    Output.Emit("{\"ok\":false,\"reason\":" + Output.Str(reason)
                        + ",\"message\":" + Output.Str(result.Message ?? "") + "}");
                    return reason == "timeout" || reason == "cancel" ? Output.Cancel : Output.Failure;
                }

                Rectangle selection = ClampTo(frozen, result.Selection);
                if (selection.Width < 1 || selection.Height < 1) return Output.Fail("empty", "选区为空。");
                using (Bitmap cropped = frozen.Clone(selection, PixelFormat.Format32bppArgb))
                {
                    SavePng(cropped, outPath);
                    Output.Emit("{\"ok\":true"
                        + ",\"path\":" + Output.Str(outPath)
                        + ",\"mode\":" + Output.Str(mode)
                        + ",\"hidden\":" + (hidden ? "true" : "false")
                        + ",\"hiddenBy\":" + Output.Str(MethodName(method))
                        + ",\"width\":" + Output.Num(cropped.Width)
                        + ",\"height\":" + Output.Num(cropped.Height)
                        + ",\"rect\":{\"x\":" + Output.Num(selection.Left + screen.Bounds.X)
                        + ",\"y\":" + Output.Num(selection.Top + screen.Bounds.Y)
                        + ",\"width\":" + Output.Num(selection.Width)
                        + ",\"height\":" + Output.Num(selection.Height) + "}"
                        + ",\"scale\":1}");
                }

                if (hostWindow != IntPtr.Zero)
                {
                    Thread.Sleep(30);
                    Native.SetForegroundWindow(hostWindow);
                }
                return Output.Ok;
            }
            finally
            {
                restoreHost();
                if (frozen != null) frozen.Dispose();
            }
        }

        private static string MethodName(HostWindow.HideMethod method)
        {
            switch ((int)method)
            {
                case 1: return "cloak";
                case 2: return "offscreen";
                case 3: return "hide";
                default: return "none";
            }
        }

        private static void SavePng(Bitmap image, string outPath)
        {
            string directory = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
            image.Save(outPath, ImageFormat.Png);
        }

        private static Rectangle ClampTo(Bitmap image, Rectangle rect)
        {
            int left = Math.Max(0, Math.Min(rect.Left, image.Width));
            int top = Math.Max(0, Math.Min(rect.Top, image.Height));
            int right = Math.Max(left, Math.Min(rect.Left + rect.Width, image.Width));
            int bottom = Math.Max(top, Math.Min(rect.Top + rect.Height, image.Height));
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        // ---- 参数 ----

        private static string ArgValue(string[] args, string name)
        {
            for (int index = 0; index < args.Length; index++)
            {
                if (!string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase)) continue;
                if (index + 1 < args.Length) return args[index + 1];
                return null;
            }
            return null;
        }

        private static int? ArgInt(string[] args, string name)
        {
            string raw = ArgValue(args, name);
            if (string.IsNullOrEmpty(raw)) return null;
            int value;
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return value;
            return null;
        }

        private static Rectangle? ParseRect(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string[] parts = raw.Split(',');
            if (parts.Length != 4) return null;
            int[] numbers = new int[4];
            for (int index = 0; index < 4; index++)
            {
                int value;
                if (!int.TryParse(parts[index].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                {
                    return null;
                }
                numbers[index] = value;
            }
            if (numbers[2] < 1 || numbers[3] < 1) return null;
            return new Rectangle(numbers[0], numbers[1], numbers[2], numbers[3]);
        }
    }
}
