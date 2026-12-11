using System.Windows.Threading;
using TaskbarDrawer.Interop;

namespace TaskbarDrawer.Core;

/// <summary>
/// 监听「任务栏附近的菜单 / 弹层」：打开期间让胶囊层整体隐藏，关闭后再恢复。
///
/// 不用全局 EVENT_OBJECT_SHOW/HIDE：那会把系统里所有窗口、菜单、输入法的显示/隐藏
/// 都收进回调，代价太高（见 WindowEventWatcher 的说明）。这里只订阅低事件量的
/// 弹出菜单与鼠标抓取事件；钩子装不上时退回低频探测，不影响主流程。
/// </summary>
internal sealed class TrayPopupWatcher : IDisposable
{
    private static readonly TimeSpan RestoreDelay = TimeSpan.FromMilliseconds(150);
    private const int BarMarginPx = 8;

    private readonly Dictionary<IntPtr, int> _open = new();
    private readonly DispatcherTimer _restore;
    private readonly NativeMethods.WinEventProc _proc;

    private IntPtr _hook;
    private IntPtr _taskbar;
    private NativeMethods.RECT _bar;
    private bool _suppressed;
    private bool _disposed;

    /// <summary>true = 任务栏附近有菜单/弹层，胶囊应隐藏。事件在 UI 线程上同步触发。</summary>
    public event Action<bool> SuppressionChanged;

    internal bool IsSuppressed => _suppressed;

    internal TrayPopupWatcher()
    {
        _proc = OnWinEvent;
        _restore = new DispatcherTimer(DispatcherPriority.Background) { Interval = RestoreDelay };
        _restore.Tick += (_, _) => FinishRestore();

        try
        {
            _hook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_MENUPOPUPSTART,
                NativeMethods.EVENT_SYSTEM_CAPTUREEND,
                IntPtr.Zero, _proc, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            if (_hook == IntPtr.Zero)
                Diagnostics.Info("menu", "托盘菜单监听未就绪，退回 2 s 探测");
        }
        catch (Exception ex)
        {
            Diagnostics.Write("menu hook", ex);
        }
    }

    /// <summary>每次全量布局拿到任务栏几何后更新；任务栏句柄变化（Explorer 重启）会清掉旧弹层。</summary>
    public void UpdateContext(IntPtr taskbar, NativeMethods.RECT bar)
    {
        if (_disposed) return;

        bool taskbarChanged = taskbar != _taskbar;
        _taskbar = taskbar;
        _bar = bar;

        if (taskbarChanged && _open.Count > 0)
        {
            _open.Clear();
            _restore.Stop();
            SetSuppressed(false);
        }
    }

    /// <summary>
    /// 低频兜底：清掉已经销毁/隐藏的弹层句柄；钩子不可用时按鼠标下方窗口补一次探测。
    /// 2 s 定时器和 400 ms 守卫都会调用，开销只有几次 IsWindow。
    /// </summary>
    public void Probe()
    {
        if (_disposed) return;

        bool pruned = false;
        foreach (IntPtr hwnd in _open.Keys.ToArray())
        {
            if (NativeMethods.IsWindow(hwnd) && NativeMethods.IsWindowVisible(hwnd)) continue;
            _open.Remove(hwnd);
            pruned = true;
        }

        if (pruned)
        {
            if (_open.Count == 0) StartRestore();
            return;
        }

        if (_open.Count > 0)
        {
            SetSuppressed(true);
            return;
        }

        // 钩子正常时，弹层事件是主路径；只有监听没装上时才用光标探测兜底，
        // 避免把任务栏悬浮提示之类的常驻工具窗误当成菜单。
        if (_hook == IntPtr.Zero && TryFindPopupUnderCursor(out IntPtr popup))
        {
            _open[popup] = 1;
            Diagnostics.Info("menu", $"兜底探测到托盘弹层 hwnd=0x{popup.ToInt64():X}");
            SetSuppressed(true);
            return;
        }

        if (_suppressed) StartRestore();
    }

    private void OnWinEvent(
        IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // 交给 Win32 的回调：异常逃回原生栈会直接终止进程，只能就地隔离。
        try
        {
            if (_disposed || hwnd == IntPtr.Zero) return;

            switch (eventType)
            {
                case NativeMethods.EVENT_SYSTEM_MENUPOPUPSTART:
                case NativeMethods.EVENT_SYSTEM_CAPTURESTART:
                    TryTrack(hwnd, eventType == NativeMethods.EVENT_SYSTEM_MENUPOPUPSTART);
                    break;
                case NativeMethods.EVENT_SYSTEM_MENUPOPUPEND:
                case NativeMethods.EVENT_SYSTEM_CAPTUREEND:
                    Untrack(hwnd);
                    break;
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Write("menu event", ex);
        }
    }

    private void TryTrack(IntPtr hwnd, bool menuEvent)
    {
        IntPtr root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;

        bool hasRect = NativeMethods.GetWindowRect(root, out var rect) &&
                       rect.Right > rect.Left && rect.Bottom > rect.Top;
        bool rootIsTaskbar = _taskbar != IntPtr.Zero &&
                             (root == _taskbar ||
                              NativeMethods.GetAncestor(root, NativeMethods.GA_ROOT) == _taskbar);

        bool cursorOnTaskbar = IsCursorOnTaskbar();
        bool popupLike = IsPopupLike(root);

        if (!ShouldTrack(
                hasRect, rect, _bar, BarMarginPx,
                WindowEnumerator.IsOwnProcessWindow(root),
                NativeMethods.IsWindowVisible(root),
                rootIsTaskbar,
                cursorOnTaskbar,
                popupLike,
                menuEvent))
            return;

        _open.TryGetValue(root, out int count);
        _open[root] = count + 1;

        if (count == 0)
            Diagnostics.Info("menu",
                $"跟踪托盘弹层 hwnd=0x{root.ToInt64():X} class={NativeMethods.ClassName(root)} " +
                $"rect={(hasRect ? $"{rect.Left},{rect.Top},{rect.Right},{rect.Bottom}" : "empty")} " +
                $"menuEvent={menuEvent} cursorOnTaskbar={cursorOnTaskbar}");

        SetSuppressed(true);
    }

    private void Untrack(IntPtr hwnd)
    {
        IntPtr root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;

        if (!_open.TryGetValue(root, out int count)) return;
        if (count <= 1) _open.Remove(root);
        else _open[root] = count - 1;

        if (_open.Count == 0) StartRestore();
    }

    private void StartRestore()
    {
        if (!_suppressed || _restore.IsEnabled) return;
        _restore.Start();
    }

    private void FinishRestore()
    {
        _restore.Stop();
        if (_disposed || _open.Count > 0) return;
        SetSuppressed(false);
    }

    private void SetSuppressed(bool value)
    {
        if (_suppressed == value) return;
        _suppressed = value;

        try
        {
            SuppressionChanged?.Invoke(value);
        }
        catch (Exception ex)
        {
            Diagnostics.Write("menu suppress", ex);
        }
    }

    private bool IsCursorOnTaskbar()
    {
        if (_taskbar == IntPtr.Zero) return false;
        if (!NativeMethods.GetCursorPos(out var point)) return false;

        IntPtr hit = NativeMethods.WindowFromPoint(point);
        if (hit == IntPtr.Zero) return false;
        return hit == _taskbar ||
               NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT) == _taskbar;
    }

    private bool TryFindPopupUnderCursor(out IntPtr popup)
    {
        popup = IntPtr.Zero;
        if (_taskbar == IntPtr.Zero) return false;
        if (!NativeMethods.GetCursorPos(out var point)) return false;

        IntPtr hit = NativeMethods.WindowFromPoint(point);
        if (hit == IntPtr.Zero) return false;

        IntPtr root = NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT);
        if (root == IntPtr.Zero) root = hit;
        if (root == _taskbar ||
            NativeMethods.GetAncestor(root, NativeMethods.GA_ROOT) == _taskbar)
            return false;
        if (WindowEnumerator.IsOwnProcessWindow(root)) return false;
        if (!NativeMethods.IsWindowVisible(root)) return false;
        if (!NativeMethods.GetWindowRect(root, out var rect)) return false;
        if (rect.Right <= rect.Left || rect.Bottom <= rect.Top) return false;
        if (!IsPopupLike(root)) return false;
        if (!Intersects(rect, _bar, BarMarginPx)) return false;

        popup = root;
        return true;
    }

    /// <summary>
    /// 纯规则：是否把某个弹层算作「会盖住/干扰任务栏胶囊」。
    /// 本进程、不可见、根窗口就是任务栏的一律不算；矩形碰到任务栏才算；
    /// 矩形还没算出来时，只有鼠标正压在任务栏上、且确实是菜单/弹出窗口才认。
    /// </summary>
    internal static bool ShouldTrack(
        bool hasRect, NativeMethods.RECT popup, NativeMethods.RECT bar, int margin,
        bool ownProcess, bool visible, bool rootIsTaskbar,
        bool cursorOnTaskbar, bool popupLike, bool menuEvent)
    {
        if (ownProcess || !visible || rootIsTaskbar) return false;

        // 菜单事件本身可信：矩形碰到任务栏，或右键时光标还压在任务栏上都算。
        if (menuEvent)
        {
            if (hasRect && Intersects(popup, bar, margin)) return true;
            return cursorOnTaskbar;
        }

        // 捕获事件太宽（拖拽、滚动条、普通窗口都可能抓鼠标）：
        // 必须先确认是弹出类窗口，再看它是否真的贴着任务栏。
        if (!popupLike) return false;
        if (hasRect && Intersects(popup, bar, margin)) return true;
        return cursorOnTaskbar;
    }

    internal static bool Intersects(NativeMethods.RECT a, NativeMethods.RECT b, int margin)
        => a.Left - margin < b.Right && a.Right + margin > b.Left &&
           a.Top - margin < b.Bottom && a.Bottom + margin > b.Top;

    private static bool IsPopupLike(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (NativeMethods.ClassName(hwnd) == "#32768") return true;

        long ex = NativeMethods.ExStyle(hwnd);
        if ((ex & NativeMethods.WS_EX_TOOLWINDOW) != 0) return true;
        if (NativeMethods.Owner(hwnd) != IntPtr.Zero) return true;

        string cls = NativeMethods.ClassName(hwnd);
        return cls.Contains("ContextMenu", StringComparison.OrdinalIgnoreCase) ||
               cls.Contains("WindowsForms10.Window", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _restore.Stop();
        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }

        _open.Clear();
    }
}
