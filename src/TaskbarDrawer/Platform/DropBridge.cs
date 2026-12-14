#nullable enable
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Threading;
using TaskbarDrawer.Core.Drop;

namespace TaskbarDrawer.Platform;

internal sealed class DropBridge : IDisposable
{
    private const int IdleInterval = 500;   // 空闲 2 次/秒，只查一次按键状态
    private const int ActiveInterval = 15;  // 按住鼠标时提速，保证拖拽第一时间武装

    /// <summary>独立版 TaskbarDrop 的互斥体名：谁先创建谁生效，后来者看到 created=false 就退出。</summary>
    private const string StandaloneMutexName = @"Local\TaskbarDrop.SingleInstance";

    private readonly DropLog log;
    private readonly AppResolver resolver;
    private readonly Launcher launcher;
    private readonly List<DropOverlayForm> overlays = new();
    private readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromMilliseconds(IdleInterval) };
    private readonly DispatcherTimer maintain = new() { Interval = TimeSpan.FromSeconds(10) };

    private Mutex? instanceMutex;
    private string signature = "";
    private bool armed;
    private bool wasDown;
    private bool moved;
    private bool startedOnTaskbar;
    private Native.POINT downPoint;
    private int ticks;
    private bool running;

    public DropBridge(DropLog log)
    {
        this.log = log;
        resolver = new AppResolver(log, TaskbarModel.AllButtons);
        launcher = new Launcher(log);
    }

    public bool Start()
    {
        if (running) return true;
        if (!AcquireInstanceMutex())
        {
            log.WriteLine("检测到独立版 TaskbarDrop 正在运行，内置拖放暂不启动");
            return false;
        }

        running = true;
        poll.Interval = TimeSpan.FromMilliseconds(IdleInterval);
        var bars = TaskbarModel.Discover();
        var buttons = TaskbarModel.AllButtons(log);
        log.WriteLine($"任务栏按钮：{buttons.Count} 个 / {bars.Count} 个任务栏");
        Rebuild(bars);
        poll.Tick += OnPoll;
        maintain.Tick += OnMaintain;
        poll.Start();
        maintain.Start();
        log.WriteLine($"拖放覆盖层启动：{overlays.Count} 个任务栏");
        return true;
    }

    /// <summary>
    /// 双向互斥：独立版先跑时这里拿不到（created=false）；内置版先跑时持有同名互斥体，
    /// 独立版之后再启动会看到 created=false 自己退出——避免两套覆盖层重复处理同一次拖放。
    /// </summary>
    private bool AcquireInstanceMutex()
    {
        try
        {
            instanceMutex = new Mutex(false, StandaloneMutexName, out bool created);
            if (created) return true;
            instanceMutex.Dispose();
            instanceMutex = null;
            return false;
        }
        catch (Exception ex)
        {
            // 互斥体本身建不出来（极罕见）：宁可让内置拖放继续用，也不要整块功能消失。
            log.WriteLine("拖放互斥体创建失败: " + ex.Message);
            instanceMutex = null;
            return true;
        }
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
        if (!running) return;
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
        if (!running) return;
        ticks++;

        try
        {
            var down = (Native.GetAsyncKeyState(Native.VK_LBUTTON) & 0x8000) != 0;

            // 空闲时只查按键：不取坐标、不进业务分支
            if (!down && !armed)
            {
                if (wasDown) poll.Interval = TimeSpan.FromMilliseconds(IdleInterval);
                wasDown = false;
                return;
            }

            Native.GetCursorPos(out var cursor);

            if (down && !wasDown)
            {
                poll.Interval = TimeSpan.FromMilliseconds(ActiveInterval);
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
                poll.Interval = TimeSpan.FromMilliseconds(IdleInterval);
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

    public void Stop()
    {
        if (!running) return;
        running = false;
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
        signature = "";
        armed = false;
        instanceMutex?.Dispose();
        instanceMutex = null;
        log.WriteLine("拖放覆盖层已停止");
    }

    public void Dispose() => Stop();
}