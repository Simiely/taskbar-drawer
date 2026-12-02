using System.Windows;
using System.Windows.Interop;
using TaskbarDrawer.Interop;

namespace TaskbarDrawer.UI;

/// <summary>
/// 多屏放置：找到「该用哪块屏」的工作区，并统一做物理像素 → DIP 换算。
/// 以前面板 / 浮窗 / 排除窗口各写一份，副屏 DPI 不同时最容易出现位置偏移。
/// </summary>
public static class ScreenPlacement
{
    /// <summary>目标屏缩放：物理像素 ÷ 该值 = DIP。</summary>
    public static double ScaleOf(string device) => NativeMethods.DpiOfDevice(device) / 96.0;

    /// <summary>物理像素矩形 → DIP 矩形（必须用目标屏自己的缩放）。</summary>
    public static Rect ToDip(NativeMethods.RECT area, double scale)
        => new(area.Left / scale, area.Top / scale, area.Width / scale, area.Height / scale);

    public static NativeMethods.POINT CursorPoint()
    {
        System.Drawing.Point cursor = System.Windows.Forms.Cursor.Position;
        return new NativeMethods.POINT { X = cursor.X, Y = cursor.Y };
    }

    /// <summary>鼠标所在屏的工作区（DIP）。</summary>
    public static bool TryWorkAreaOfCursor(out Rect work)
    {
        work = default;
        if (!NativeMethods.TryGetMonitorOfPoint(CursorPoint(), out var monitor)) return false;
        work = ToDip(monitor.rcWork, ScaleOf(monitor.szDevice));
        return true;
    }

    /// <summary>窗口所在屏的工作区（DIP）；窗口还没创建时退回鼠标所在屏。</summary>
    public static bool TryWorkAreaOfWindow(Window window, out Rect work)
    {
        work = default;
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(hwnd, out var rect) &&
            NativeMethods.TryGetMonitorOfRect(rect, out var monitor))
        {
            work = ToDip(monitor.rcWork, ScaleOf(monitor.szDevice));
            return true;
        }
        return TryWorkAreaOfCursor(out work);
    }

    /// <summary>按设备名取工作区（Toast 跟随「操作发生的那块屏」）。</summary>
    public static bool TryWorkAreaOfDevice(string device, out Rect work)
    {
        work = default;
        if (string.IsNullOrEmpty(device) || !NativeMethods.TryGetMonitorOfDevice(device, out var monitor))
            return false;
        work = ToDip(monitor.rcWork, ScaleOf(monitor.szDevice));
        return true;
    }

    /// <summary>
    /// 把窗口左上角夹进工作区（四周留 margin，右下再留 4 px）：
    /// 换分辨率 / 拔掉副屏后，恢复的位置不会落在屏幕外。
    /// </summary>
    public static Point Clamp(Rect work, double left, double top, double width, double height,
        double margin = 8)
        => new(
            Math.Min(Math.Max(left, work.Left + margin),
                Math.Max(work.Left + margin, work.Right - width - margin - 4)),
            Math.Min(Math.Max(top, work.Top + margin),
                Math.Max(work.Top + margin, work.Bottom - height - margin - 4)));
}
