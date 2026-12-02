using System.Drawing;
using System.Threading.Tasks;

internal sealed class DropBridge : IDisposable
{
    private const int IdleInterval = 200;   // 空闲 5 次/秒，只查一次按键状态
    private const int ActiveInterval = 15;  // 按住鼠标时提速，保证拖拽第一时间武装

    private readonly Logger log;
    private readonly AppResolver resolver;
    private readonly Launcher launcher;
    private readonly List<DropOverlayForm> overlays = new();
    private readonly System.Windows.Forms.Timer poll = new() { Interval = 25 };
    private readonly System.Windows.Forms.Timer maintain = new() { Interval = 3000 };

    private string signature = "";
    private bool armed;
    private bool wasDown;
    private bool moved;
    private bool startedOnTaskbar;
    private Native.POINT downPoint;
    private int ticks;
    private bool disposed;

    public DropBridge(Logger log)
    {
        this.log = log;
        resolver = new AppResolver(log);
        launcher = new Launcher(log);
    }

    public void Start()
    {
        poll.Interval = IdleInterval;
        Rebuild(TaskbarModel.Discover());
        poll.Tick += OnPoll;
        maintain.Tick += OnMaintain;
        poll.Start();
        maintain.Start();
        log.WriteLine($"覆盖层启动：{overlays.Count} 个任务栏");
    }

    /// <summary>任务栏换样式 / 改位置 / Explorer 重启后重建覆盖层。</summary>
    private void Rebuild(List<TaskbarInfo> bars)
    {
        foreach (var form in overlays)
        {
            form.Hide();
            form.Dispose();
        }
        overlays.Clear();
        armed = false;

        foreach (var bar in bars)
        {
            var form = new DropOverlayForm(bar.Rect, HandleDrop);
            overlays.Add(form);
            form.Show();
            Native.SetClickThrough(form.Handle, true);
        }

        signature = TaskbarModel.Signature(bars);
        log.WriteLine("任务栏几何: " + (signature.Length == 0 ? "（无）" : signature));
    }

    private void OnMaintain(object? sender, EventArgs e)
    {
        if (disposed) return;
        try
        {
            if (armed)
            {
                ReassertTopmost();
                return;
            }

            var bars = TaskbarModel.Discover();
            if (TaskbarModel.Signature(bars) != signature) Rebuild(bars);
        }
        catch (Exception ex)
        {
            log.WriteLine("维护失败: " + ex.Message);
        }
    }

    /// <summary>
    /// 拖拽检测：左键按下 + 位移超过阈值，且起点不在任务栏上（不干扰任务栏自身的点击 / 拖动）。
    /// 武装后覆盖层可被 OLE 命中，拖拽进入任务栏即收到 DragEnter / Drop。
    /// </summary>
    private void OnPoll(object? sender, EventArgs e)
    {
        if (disposed) return;
        ticks++;

        try
        {
            var down = (Native.GetAsyncKeyState(Native.VK_LBUTTON) & 0x8000) != 0;

            // 空闲时只查按键：不取坐标、不进业务分支
            if (!down && !armed)
            {
                if (wasDown) poll.Interval = IdleInterval;
                wasDown = false;
                return;
            }

            Native.GetCursorPos(out var cursor);

            if (down && !wasDown)
            {
                poll.Interval = ActiveInterval;
                downPoint = cursor;
                moved = false;
                startedOnTaskbar = overlays.Any(form => form.Bounds.Contains(cursor.X, cursor.Y));
            }
            else if (down)
            {
                if (!moved && (Math.Abs(cursor.X - downPoint.X) + Math.Abs(cursor.Y - downPoint.Y)) >= 5)
                    moved = true;
                if (moved && !startedOnTaskbar && !armed)
                    SetArmed(true, "drag detected");
            }
            else if (wasDown)
            {
                poll.Interval = IdleInterval;
                if (armed) SetArmed(false, "button up");
            }

            wasDown = down;

            if (armed && ticks % 40 == 0) ReassertTopmost();
        }
        catch (Exception ex)
        {
            log.WriteLine("拖拽检测失败: " + ex.Message);
        }
    }

    private void SetArmed(bool on, string reason)
    {
        var changed = armed != on;
        armed = on;
        foreach (var form in overlays) Native.SetClickThrough(form.Handle, !on);
        if (changed) log.WriteLine(on ? "覆盖层已武装" : $"覆盖层已复位（{reason}）");
        if (on) ReassertTopmost();
    }

    private void HandleDrop(DragEventArgs e)
    {
        var files = e.Data?.GetData(DataFormats.FileDrop) as string[];
        log.WriteLine($"落点 ({e.X},{e.Y}) 文件数={files?.Length ?? 0}");
        if (files == null || files.Length == 0) return;

        // 先恢复穿透并立即返回，避免阻塞 OLE 拖拽循环；解析与启动放到后台线程
        SetArmed(false, "drop");

        var point = new Point(e.X, e.Y);
        Task.Run(() => ResolveAndLaunch(point, files));
    }

    private void ResolveAndLaunch(Point point, string[] files)
    {
        try
        {
            var hit = TaskbarModel.ButtonAt(point, log);
            if (hit == null)
            {
                log.WriteLine("落点不在任务栏按钮上");
                return;
            }

            log.WriteLine($"落点按钮 '{hit.Name}' aid='{hit.AutomationId}' rect={hit.Rect}");
            var target = resolver.Resolve(hit);
            if (target == null)
            {
                log.WriteLine("该按钮没有可启动的目标（特殊按钮暂不支持）");
                return;
            }

            launcher.Launch(target, files);
        }
        catch (Exception ex)
        {
            log.WriteLine("处理拖放失败: " + ex.Message);
        }
    }

    private void ReassertTopmost()
    {
        foreach (var form in overlays)
        {
            Native.SetWindowPos(form.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        poll.Stop();
        maintain.Stop();
        poll.Tick -= OnPoll;
        maintain.Tick -= OnMaintain;
        foreach (var form in overlays)
        {
            form.Hide();
            form.Dispose();
        }
        overlays.Clear();
    }
}
