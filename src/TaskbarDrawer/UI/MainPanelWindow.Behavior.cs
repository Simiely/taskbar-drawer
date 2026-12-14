using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using TaskbarDrawer.Core;
using TaskbarDrawer.Core.Commands;
using TaskbarDrawer.Interop;
using Forms = System.Windows.Forms;
using static TaskbarDrawer.UI.Ui;


namespace TaskbarDrawer.UI;

/// <summary>
/// 窗口行为：显示/定位、生命周期回调、热键录制。
/// </summary>
public sealed partial class MainPanelWindow : ToolWindowBase
{

    /// <summary>
    /// 打开面板：优先回到上次关闭时的位置；没有记录或位置已不在屏幕内时，贴光标所在屏右下角。
    /// 置顶状态由窗体自身保证。
    /// </summary>
    public void ShowPanel()
    {
        if (!IsVisible)
        {
            bool restored = TryRestorePosition();
            // 先补齐隐藏期间攒下的内容，UpdateLayout 才能量到正确高度。
            FlushSurface();
            Show();
            UpdateLayout();
            // 高度上限要按「面板将要出现的那块屏」重算：主屏 4K、副屏 1080p 时
            // 按主屏工作区算出来的高度会超出副屏，底部按钮点不到。
            // 恢复位置时窗口已经在目标屏上；首次弹出时窗口还在默认位置，用鼠标所在屏。
            if (!ApplyMonitorSizing(preferCursor: !restored))
                ApplyMonitorSizing(preferCursor: true);
            UpdateLayout();
            if (restored) ClampToWorkArea();
            else PositionCorner();
        }
        Activate();
    }

    /// <summary>退出程序时置 true：允许真正关闭窗口，否则 Closing 一律转成隐藏。</summary>
    public bool AllowClose { get; set; }

    /// <summary>标题栏和面板底部同时显示版本号；每轮迭代由 AppShell 传入。</summary>
    public void SetVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return;
        Title = $"任务栏收纳 v{version}";
    }

    /// <summary>把上一次的位置套上去；没记录返回 false。</summary>
    private bool TryRestorePosition()
    {
        var saved = SavedPosition;
        if (saved == null) return false;
        Left = saved.Value.Left;
        Top = saved.Value.Top;
        return true;
    }

    /// <summary>恢复的位置可能在屏幕外（换分辨率 / 拔掉副屏）：拉回最近的可用区域。</summary>
    private void ClampToWorkArea()
    {
        double height = ActualHeight > 0 ? ActualHeight : EstimatedHeight;
        if (!ScreenPlacement.TryWorkAreaOfWindow(this, out var work)) return;

        Point clamped = ScreenPlacement.Clamp(work, Left, Top, Width, height);
        Left = clamped.X;
        Top = clamped.Y;
    }

    private void PositionCorner()
    {
        // 跟着鼠标所在的显示器走：多屏下点哪块屏的托盘 / 胶囊，面板就出现在哪块屏，
        // 不再永远贴主屏右下角（副屏用户会以为面板「跑到别处去了」）。
        if (!ScreenPlacement.TryWorkAreaOfCursor(out var work)) return;

        double height = ActualHeight > 0 ? ActualHeight : EstimatedHeight;
        Left = Math.Max(work.Left + 8, work.Right - Width - 12);
        Top = Math.Max(work.Top + 8, work.Bottom - height - 12);
    }

    /// <summary>
    /// 按目标显示器的工作区重算两处高度上限（主滚动区 / 场景列表）。
    /// 这两处原来用 SystemParameters.WorkArea（永远是主屏），小副屏上会把窗口顶出屏幕。
    /// </summary>
    /// <param name="preferCursor">true = 用鼠标所在屏（首次弹出 / 面板还没定位）；false = 用窗口当前所在屏。</param>
    private bool ApplyMonitorSizing(bool preferCursor)
    {
        bool found = preferCursor
            ? ScreenPlacement.TryWorkAreaOfCursor(out var work)
            : ScreenPlacement.TryWorkAreaOfWindow(this, out work);
        if (!found) return false;

        double workHeight = work.Height;
        if (_rootScroll != null) _rootScroll.MaxHeight = Math.Max(320, workHeight - 40);
        if (_sceneScroll != null) _sceneScroll.MaxHeight = Math.Max(180, workHeight * 0.45);
        return true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // 面板是普通可激活窗口，但用工具窗样式保证不占 Alt+Tab 和任务栏。
        NativeMethods.ApplyToolWindowStyle(new WindowInteropHelper(this).Handle);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);

        // 录制中点了别的窗口：面板收不到后续按键，但 _recording 会一直为 true，
        // 结果热键被永久忽略、用户以为程序坏了。这里主动收尾。
        if (!_recording) return;
        StopRecording();
        ShowStatus("已取消修改", Theme.TextMuted);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // 关闭 = 隐藏：常驻程序只能从托盘菜单退出（退出时 AllowClose=true 放行）。
        if (AllowClose) return;
        e.Cancel = true;
        // 面板藏起来时网卡弹层不会自己收：不关掉，它的 1 s 刷新定时器会一直跑。
        _networkInterfacePopup.IsOpen = false;
        Hide();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        if (!_recording)
        {
            if (e.Key == Key.Escape)
            {
                _networkInterfacePopup.IsOpen = false;
                Hide();
            }
            return;
        }

        e.Handled = true;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            StopRecording();
            ShowStatus("已取消修改", Theme.TextMuted);
            return;
        }

        if (IsModifierKey(key) || e.IsRepeat)
        {
            ShowStatus("继续按一个非修饰键（如 S、F2、Space）", Theme.TextMuted);
            return;
        }

        uint modifiers = ModifierBits();
        if ((modifiers & (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_WIN)) == 0)
        {
            ShowStatus("快捷键至少要包含 Ctrl / Alt / Win 之一", Theme.DangerBrush);
            return;
        }

        uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0) return;
        CommandRequested?.Invoke(new ChangeHotkeyCommand(modifiers, virtualKey));
    }

    private void StartRecording()
    {
        _recording = true;
        _stashEditLabel.Text = "按下…";
        _stashEditLabel.Foreground = Theme.AccentBrush;
        ShowStatus("按下新的组合键（需含 Ctrl / Alt / Win），Esc 取消", Theme.TextMuted);
    }

    private void StopRecording()
    {
        _recording = false;
        _stashEditLabel.Text = "修改";
        _stashEditLabel.Foreground = Theme.TextPrimary;
    }

    private static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    private static uint ModifierBits()
    {
        uint modifiers = 0;
        ModifierKeys keys = Keyboard.Modifiers;
        if ((keys & ModifierKeys.Control) != 0) modifiers |= NativeMethods.MOD_CONTROL;
        if ((keys & ModifierKeys.Alt) != 0) modifiers |= NativeMethods.MOD_ALT;
        if ((keys & ModifierKeys.Shift) != 0) modifiers |= NativeMethods.MOD_SHIFT;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= NativeMethods.MOD_WIN;
        return modifiers;
    }
}
