using System.Drawing;
using System.Windows.Automation;

internal sealed record TaskbarInfo(string ClassName, IntPtr Handle, Rectangle Rect);

internal sealed record ButtonHit(string Name, string? AutomationId, Rectangle Rect);

internal static class TaskbarModel
{
    public static List<TaskbarInfo> Discover()
    {
        var result = new List<TaskbarInfo>();
        AddAll("Shell_TrayWnd");
        AddAll("Shell_SecondaryTrayWnd");
        return result;

        void AddAll(string className)
        {
            var hwnd = IntPtr.Zero;
            while ((hwnd = Native.FindWindowEx(IntPtr.Zero, hwnd, className, null)) != IntPtr.Zero)
            {
                if (Native.GetWindowRect(hwnd, out var rect) && rect.Right > rect.Left && rect.Bottom > rect.Top)
                    result.Add(new TaskbarInfo(className, hwnd, rect.ToRectangle()));
            }
        }
    }

    public static string Signature(List<TaskbarInfo> bars) =>
        string.Join("|", bars.Select(bar => $"{bar.Handle}:{bar.Rect}"));

    /// <summary>枚举所有任务栏按钮（含无 AutomationId 的经典按钮），供按名称回查应用标识。</summary>
    public static List<ButtonHit> AllButtons(Logger log)
    {
        var result = new List<ButtonHit>();
        foreach (var bar in Discover())
        {
            try
            {
                var root = AutomationElement.FromHandle(bar.Handle);
                var condition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
                foreach (AutomationElement element in root.FindAll(TreeScope.Descendants, condition))
                {
                    try
                    {
                        var current = element.Current;
                        var rect = current.BoundingRectangle;
                        if (rect.Width < 1 || rect.Height < 1) continue;

                        result.Add(new ButtonHit(current.Name ?? "", ReadAutomationId(current),
                            Rectangle.FromLTRB((int)rect.Left, (int)rect.Top, (int)rect.Right, (int)rect.Bottom)));
                    }
                    catch
                    {
                        // 单个元素读不到就跳过
                    }
                }
            }
            catch (Exception ex)
            {
                log.WriteLine("UIA 树枚举失败: " + ex.Message);
            }
        }

        return result;
    }


    /// <summary>
    /// 按屏幕点找任务栏按钮。
    /// 经典任务栏（StartAllBack）用 FromPoint 最可靠；Win11 原生任务栏 FromPoint 只返回背景，
    /// 必须枚举 UIA 树按按钮矩形命中。
    /// </summary>
    public static ButtonHit? ButtonAt(Point screenPoint, Logger log)
    {
        var fromPoint = TryFromPoint(screenPoint);
        if (fromPoint != null) return fromPoint;

        foreach (var bar in Discover())
        {
            if (!bar.Rect.Contains(screenPoint)) continue;
            var hit = TryTree(bar, screenPoint, log);
            if (hit != null) return hit;
        }

        return null;
    }

    private static ButtonHit? TryFromPoint(Point screenPoint)
    {
        try
        {
            var element = AutomationElement.FromPoint(new System.Windows.Point(screenPoint.X, screenPoint.Y));
            if (element == null) return null;

            var current = element.Current;
            var name = current.Name;
            if (string.IsNullOrWhiteSpace(name)) return null;

            var isButton = current.ControlType == ControlType.Button
                           || name.Contains("运行窗口", StringComparison.Ordinal)
                           || name.Contains("running window", StringComparison.OrdinalIgnoreCase);
            if (!isButton) return null;

            var rect = current.BoundingRectangle;
            if (rect.Width < 1 || rect.Height < 1) return null;
            return new ButtonHit(name, ReadAutomationId(current),
                Rectangle.FromLTRB((int)rect.Left, (int)rect.Top, (int)rect.Right, (int)rect.Bottom));
        }
        catch
        {
            return null;
        }
    }

    private static ButtonHit? TryTree(TaskbarInfo bar, Point screenPoint, Logger log)
    {
        try
        {
            var root = AutomationElement.FromHandle(bar.Handle);
            var condition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var all = root.FindAll(TreeScope.Descendants, condition);
            foreach (AutomationElement element in all)
            {
                try
                {
                    var current = element.Current;
                    if (current.ControlType != ControlType.Button) continue;
                    if (string.IsNullOrWhiteSpace(current.Name)) continue;

                    var rect = current.BoundingRectangle;
                    if (rect.Width < 1 || rect.Height < 1) continue;
                    if (screenPoint.X < rect.Left || screenPoint.X >= rect.Right) continue;
                    if (screenPoint.Y < rect.Top || screenPoint.Y >= rect.Bottom) continue;

                    return new ButtonHit(current.Name, ReadAutomationId(current),
                        Rectangle.FromLTRB((int)rect.Left, (int)rect.Top, (int)rect.Right, (int)rect.Bottom));
                }
                catch
                {
                    // 单个元素读不到就跳过
                }
            }
        }
        catch (Exception ex)
        {
            log.WriteLine("UIA 树枚举失败: " + ex.Message);
        }

        return null;
    }

    /// <summary>Win11 原生任务栏按钮的 AutomationId 带应用标识（Appid: ...），部分元素读取会抛异常。</summary>
    private static string? ReadAutomationId(AutomationElement.AutomationElementInformation current)
    {
        try
        {
            return string.IsNullOrWhiteSpace(current.AutomationId) ? null : current.AutomationId;
        }
        catch
        {
            return null;
        }
    }
}
