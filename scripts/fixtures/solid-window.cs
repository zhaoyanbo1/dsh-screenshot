// 冒烟测试用的夹具窗口：一块纯洋红色的无边框置顶窗口。
//
// 验证「隐藏当前窗口」模式时，先对着它截一张（应该整片洋红），再让框选器以
// 它的 pid 跑 hide 模式（应该截不到它，画面是它下面的桌面）。用固定颜色是为了
// 能直接按像素判定，不依赖肉眼。
//
// 只用 C# 5 语法（由系统自带 csc.exe 现场编译）。

using System;
using System.Drawing;
using System.Windows.Forms;

namespace DshSnipFixture
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            int x = args.Length > 0 ? int.Parse(args[0]) : 200;
            int y = args.Length > 1 ? int.Parse(args[1]) : 200;
            int width = args.Length > 2 ? int.Parse(args[2]) : 480;
            int height = args.Length > 3 ? int.Parse(args[3]) : 320;

            Form form = new Form();
            form.FormBorderStyle = FormBorderStyle.None;
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = new Rectangle(x, y, width, height);
            form.BackColor = Color.Magenta;
            form.TopMost = true;
            form.ShowInTaskbar = false;
            form.Show();
            Application.DoEvents();

            Console.WriteLine("{\"pid\":" + System.Diagnostics.Process.GetCurrentProcess().Id + "}");
            Console.Out.Flush();
            Application.Run(form);
        }
    }
}
