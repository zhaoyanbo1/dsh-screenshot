// Exercise the real overlay on top of solid-window.cs. Send messages only to
// the test process, without moving the system cursor or clicking the desktop.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

internal static class DragPreview
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("user32.dll")] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref Point point);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr key, IntPtr data);
    [DllImport("user32.dll")] static extern bool UpdateWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    static IntPtr WaitForOverlay(Process child)
    {
        for (int i = 0; i < 250 && !child.HasExited; i++)
        {
            IntPtr hwnd = FindWindow("DshSnipOverlay", null);
            uint pid;
            if (hwnd != IntPtr.Zero && GetWindowThreadProcessId(hwnd, out pid) != 0 && pid == child.Id)
                return hwnd;
            Thread.Sleep(20);
        }
        throw new Exception("Test overlay did not open");
    }

    static void Mouse(IntPtr hwnd, uint message, int x, int y)
    {
        SendMessage(hwnd, message, new IntPtr(message == 0x202 ? 0 : 1), new IntPtr(x | (y << 16)));
        // Force separate WM_PAINTs. A single jump to the end bypasses the incremental path.
        if (message != 0x202) UpdateWindow(hwnd);
    }

    static void CheckPixel(IntPtr hwnd, int x, int y, bool selected)
    {
        IntPtr dc = GetDC(hwnd);
        uint color;
        try { color = GetPixel(dc, x, y); }
        finally { ReleaseDC(hwnd, dc); }
        int expected = selected ? 255 : 130;
        if (Math.Abs((int)(color & 255) - expected) > 5 || (color & 0xff00) > 0x500 ||
            Math.Abs((int)((color >> 16) & 255) - expected) > 5)
            throw new Exception(string.Format("Pixel ({0},{1}) = {2:X6}, selected={3}", x, y, color, selected));
    }

    static int Main(string[] args)
    {
        // Match dsh-snip so Windows does not rescale pointer messages across monitors.
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch (EntryPointNotFoundException) { SetProcessDpiAwareness(2); }
        var start = new ProcessStartInfo(args[0], "capture --mode keep --timeout-ms 7000 --out \"" + args[1] + "\"");
        start.UseShellExecute = false;
        using (Process child = Process.Start(start))
        {
            try
            {
                IntPtr hwnd = WaitForOverlay(child);
                child.WaitForInputIdle(2000);
                Point p = new Point(int.Parse(args[2]) + 40, int.Parse(args[3]) + 40);
                if (!ScreenToClient(hwnd, ref p)) throw new Exception("Cannot map virtual screen coordinates");
                Mouse(hwnd, 0x201, p.X, p.Y);
                for (int i = 1; i <= 40; i++)
                    Mouse(hwnd, 0x200, p.X + 8 * i, p.Y + 5 * i);
                DwmFlush();
                CheckPixel(hwnd, p.X + 40, p.Y + 150, true);
                CheckPixel(hwnd, p.X + 260, p.Y + 40, true);
                for (int i = 39; i >= 16; i--)
                    Mouse(hwnd, 0x200, p.X + 8 * i, p.Y + 5 * i);
                DwmFlush();
                CheckPixel(hwnd, p.X + 40, p.Y + 150, false);
                CheckPixel(hwnd, p.X + 260, p.Y + 40, false);
                CheckPixel(hwnd, p.X + 36, p.Y + 58, true);
                Mouse(hwnd, 0x202, p.X + 128, p.Y + 80);
                if (!child.WaitForExit(5000)) throw new Exception("Mouse release did not finish capture");
                return child.ExitCode;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
            finally { if (!child.HasExited) child.Kill(); }
        }
    }
}
