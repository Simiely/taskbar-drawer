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
using TaskbarDrawer.Interop;
using Forms = System.Windows.Forms;
using static TaskbarDrawer.UI.Ui;

namespace TaskbarDrawer.UI;

/// <summary>
/// 主面板（参照 Apple HIG 的深色语义配色）：打开时置顶，贴右下角弹出。
/// 内容分三块——场景（运行中 + 已关闭，逐行收起 / 展开）、开关（iOS 风格）、新建场景热键（查看 + 录制修改）。
/// 关闭面板只隐藏，不退出程序；按 Esc 也能收起。
/// </summary>
public sealed class MainPanelWindow : Window
{
    private const double PanelWidth = 400;
    private const double EstimatedHeight = 640;

    private readonly StackPanel _sceneList = new();
    private ScrollViewer _rootScroll;
    private ScrollViewer _sceneScroll;
    private readonly TextBlock _summary;
    private readonly TextBlock _emptyHint;
    private readonly ToggleRow _singleRow;
    private readonly NavRow _exclusionRow;
    private readonly ToggleRow _autoStartRow;
    private readonly ToggleRow _taskbarDropRow;
    private readonly ToggleRow _monitorNetRow;
    private readonly ToggleRow _monitorCpuRow;
    private readonly ToggleRow _monitorMemRow;
    private readonly NavRow _monitorIntervalRow;
    private readonly NavRow _networkInterfaceRow;
    private readonly Popup _networkInterfacePopup;
    private readonly StackPanel _networkInterfaceMenu;
    private readonly DispatcherTimer _networkInterfaceRefreshTimer;
    private readonly Dictionary<string, TextBlock> _networkInterfaceSpeedLabels = new(StringComparer.OrdinalIgnoreCase);
    private TextBlock _autoNetworkSpeed;
    private int _monitorInterval = 1;
    private string _networkInterfaceId = NetworkInterfaceRules.Automatic;
    private IReadOnlyList<NetworkInterfaceSample> _networkInterfaces = Array.Empty<NetworkInterfaceSample>();
    private static readonly int[] MonitorIntervals = { 1, 2, 5 };
    private readonly TextBlock _stashHotkeyValue;
    private readonly TextBlock _stashEditLabel;
    private readonly TextBlock _status;
    private Slider _appIconSlider;
    private TextBlock _appIconValue;
    private Slider _badgeSlider;
    private TextBlock _badgeValue;

    // 隐藏期间收到的数据：不建 UI，等 ShowPanel 时一次性补上。
    private IReadOnlyList<StashGroupSummary> _pendingGroups = Array.Empty<StashGroupSummary>();
    private IReadOnlyList<SavedGroupSummary> _pendingSaved = Array.Empty<SavedGroupSummary>();
    private int _pendingTotal;
    private bool _surfaceDirty;
    private string _sceneSignature;

    private bool _recording;

    public MainPanelWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Height;
        Width = PanelWidth;

        _summary = Text("", 11, FontWeights.Normal, Theme.TextSecondary);

        _emptyHint = Text("还没有场景。点「＋ 新建场景」把当前窗口收成一个场景。",
            11.5, FontWeights.Normal, Theme.TextMuted);
        _emptyHint.TextWrapping = TextWrapping.Wrap;
        _emptyHint.Margin = new Thickness(2, 8, 0, 0);

        _singleRow = new ToggleRow("单窗口模式", null,
            value => SingleWindowRequested?.Invoke(value), "panel.singleWindow");
        _exclusionRow = new NavRow("排除管理", () => ExclusionsRequested?.Invoke(), "panel.exclusions");
        _exclusionRow.Root.ToolTip =
            "在右侧打开排除管理：勾选 / 添加不参与单窗口模式的应用；资源管理器是内置项，可关不可删";
        _autoStartRow = new ToggleRow("开机自启", null,
            value => AutoStartRequested?.Invoke(value), "panel.autoStart");
        _taskbarDropRow = new ToggleRow("拖放打开", "拖文件到图标上打开",
            value => TaskbarDropRequested?.Invoke(value), "panel.taskbarDrop");
        _taskbarDropRow.Root.ToolTip = "把文件拖到任务栏图标上，用对应应用打开";

        _monitorNetRow = new ToggleRow("网速", null,
            value => MonitorNetworkRequested?.Invoke(value), "panel.monitorNet");
        _monitorCpuRow = new ToggleRow("CPU", null,
            value => MonitorCpuRequested?.Invoke(value), "panel.monitorCpu");
        _monitorMemRow = new ToggleRow("内存", null,
            value => MonitorMemoryRequested?.Invoke(value), "panel.monitorMem");
        _monitorIntervalRow = new NavRow("刷新间隔", CycleMonitorInterval, "panel.monitorInterval");
        _monitorIntervalRow.SetSummary("1 秒");
        _networkInterfaceRow = new NavRow("网卡", ShowNetworkInterfaceMenu, "panel.networkInterface");
        _networkInterfaceRow.SetSummary("自动");
        _networkInterfaceRow.Root.ToolTip = "选择网速统计哪块网卡：弹出菜单里能看到每块网卡的实时上下行，方便判断";

        _networkInterfaceMenu = new StackPanel();
        _networkInterfacePopup = new Popup
        {
            AllowsTransparency = true,
            StaysOpen = false,
            PlacementTarget = _networkInterfaceRow.Root,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 6,
            PopupAnimation = PopupAnimation.Fade,
            Child = new Border
            {
                Width = 330,
                Background = Theme.PanelBackground,
                BorderBrush = Theme.PanelBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6),
                Child = new ScrollViewer
                {
                    MaxHeight = 360,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = _networkInterfaceMenu
                }
            }
        };
        _networkInterfaceRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _networkInterfaceRefreshTimer.Tick += (_, _) =>
        {
            if (_networkInterfacePopup.IsOpen) RefreshNetworkInterfaceSpeeds();
        };
        _networkInterfacePopup.Closed += (_, _) => _networkInterfaceRefreshTimer.Stop();

        // 真实热键由 AppShell 在装配后写入；这里只是占位，不写死默认组合，
        // 免得用户在配置里改过热键后，面板先闪一下旧文案。
        _stashHotkeyValue = Text("", 11, FontWeights.SemiBold, Theme.TextPrimary);
        _status = Text("", 11, FontWeights.Normal, Theme.TextMuted);
        _status.Margin = new Thickness(2, 10, 0, 0);
        _status.TextWrapping = TextWrapping.Wrap;

        var stashEdit = Ui.Id(
            Ui.ActionButton("修改", () => StartRecording(), accent: false, enabled: true, out _stashEditLabel),
            "panel.hotkey");

        Content = BuildRoot(stashEdit);

        // 每次隐藏（✕ / Esc / 失焦关闭）都记下当前位置：
        // 下次打开就回到这里，而不是永远弹回右下角。
        IsVisibleChanged += (_, e) =>
        {
            if ((bool)e.NewValue) return;
            _networkInterfacePopup.IsOpen = false;
            if (double.IsNaN(Left) || double.IsNaN(Top)) return;
            SavedPosition = (Left, Top);
            PositionChanged?.Invoke(Left, Top);
        };
    }

    public event Action StashRequested;
    public event Action<int> SceneToggleRequested;
    public event Action<int> SceneCloseRequested;
    public event Action<string> SavedToggleRequested;

    /// <summary>打开场景详情（移除 / 追加窗口、重命名、删除、换标识）。</summary>
    public event Action<string> SavedEditRequested;

    /// <summary>打开说明窗口（软件截图 + 标注）。</summary>
    public event Action HelpRequested;
    public event Action ExpandLatestRequested;
    public event Action ExpandAllRequested;
    public event Action<bool> SingleWindowRequested;

    /// <summary>打开右侧的排除管理窗。</summary>
    public event Action ExclusionsRequested;
    public event Action<bool> AutoStartRequested;
    public event Action<bool> TaskbarDropRequested;
    public event Action<bool> MonitorNetworkRequested;
    public event Action<bool> MonitorCpuRequested;
    public event Action<bool> MonitorMemoryRequested;
    public event Action<int> MonitorIntervalRequested;

    /// <summary>网卡选择变化：空字符串 = 自动，否则是 NetworkInterface.Id。</summary>
    public event Action<string> NetworkInterfaceRequested;
    public event Action<uint, uint> HotkeyChangeRequested;

    /// <summary>场景图标里程序原图标的大小（比例 0.55–1.0）。</summary>
    public event Action<double> AppIconScaleRequested;

    /// <summary>场景图标里场景标识的大小（比例 0.25–0.65）。</summary>
    public event Action<double> SceneBadgeScaleRequested;

    /// <summary>面板隐藏时抛出当前位置（DIP），由组合根写入配置。</summary>
    public event Action<double, double> PositionChanged;

    /// <summary>上次关闭时记住的位置；null 表示还没记录过（按光标所在屏右下角弹出）。</summary>
    public (double Left, double Top)? SavedPosition { get; set; }

    /// <summary>正在录制新热键：此时不要响应系统热键，避免把按键操作吞掉。</summary>
    public bool Recording => _recording;

    /// <summary>刷新场景列表（收纳 / 展开 / 收起 / 关闭 / 删除后由 AppShell 调用）。</summary>
    public void SetScenes(
        IReadOnlyList<StashGroupSummary> running,
        IReadOnlyList<SavedGroupSummary> dormant,
        int total)
    {
        string signature = SignatureOf(running, dormant, total);
        bool changed = signature != _sceneSignature;
        _sceneSignature = signature;

        _pendingGroups = running;
        _pendingSaved = dormant;
        _pendingTotal = total;
        if (IsVisible)
        {
            if (changed) ApplyScenes();
        }
        else if (changed)
        {
            _surfaceDirty = true;
        }
    }

    /// <summary>面板内容的稳定签名：字段没变就不重建整块场景列表。</summary>
    private static string SignatureOf(
        IReadOnlyList<StashGroupSummary> running,
        IReadOnlyList<SavedGroupSummary> dormant,
        int total)
    {
        var builder = new StringBuilder();
        builder.Append(total).Append('|').Append(running.Count).Append('|');
        foreach (var group in running)
        {
            builder.Append(group.Id).Append('|')
                .Append(group.CreatedAt.Ticks).Append('|')
                .Append(group.Count).Append('|')
                .Append(group.Expanded).Append('|')
                .Append(group.SavedId).Append('|')
                .Append(group.Name).Append('|')
                .Append(group.Badge?.Color).Append('|')
                .Append(group.Badge?.Number).Append('|')
                .Append(group.Badge?.Right).Append('|')
                .Append(string.Join("/", group.Titles)).Append(';');
        }

        builder.Append('|').Append(dormant.Count).Append('|');
        foreach (var group in dormant)
        {
            builder.Append(group.Id).Append('|')
                .Append(group.Name).Append('|')
                .Append(group.Count).Append('|')
                .Append(group.Badge?.Color).Append('|')
                .Append(group.Badge?.Number).Append('|')
                .Append(group.Badge?.Right).Append('|')
                .Append(string.Join("/", group.Titles)).Append(';');
        }
        return builder.ToString();
    }

    /// <summary>
    /// 面板隐藏时只记数据、不建行：展开 / 收起是热键高频路径，
    /// 实测全量重建要几毫秒，隐藏时做纯属浪费。
    /// </summary>
    private void ApplyScenes()
    {
        _sceneList.Children.Clear();
        foreach (var group in _pendingGroups)
            _sceneList.Children.Add(BuildSceneRow(group));
        foreach (var group in _pendingSaved)
            _sceneList.Children.Add(BuildClosedSceneRow(group));

        int count = _pendingGroups.Count + _pendingSaved.Count;
        _emptyHint.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _summary.Text = _pendingTotal > 0 ? $"{_pendingTotal} 个窗口 · {count} 个场景" : "";
    }

    private void FlushSurface()
    {
        if (!_surfaceDirty) return;
        _surfaceDirty = false;
        ApplyScenes();
    }

    public void SetSingleWindow(bool value) => _singleRow.Set(value);

    /// <summary>更新「排除管理」入口右侧的摘要：资源管理器状态 + 用户添加的应用数。</summary>
    public void SetExclusionSummary(bool explorerEnabled, int userCount)
    {
        string summary;
        if (userCount > 0)
            summary = explorerEnabled ? $"资源管理器 + {userCount} 个应用" : $"{userCount} 个应用";
        else
            summary = explorerEnabled ? "资源管理器" : "未排除任何应用";
        _exclusionRow.SetSummary(summary);
    }

    public void SetAutoStart(bool value) => _autoStartRow.Set(value);

    /// <summary>把配置里的两个尺寸套到滑块上（0.8 → 80%）。</summary>
    public void SetSceneIconSizes(double appIconScale, double badgeScale)
    {
        _appIconSlider.Value = Math.Round(SceneIconMetrics.ClampAppIconScale(appIconScale) * 100);
        _appIconValue.Text = $"{_appIconSlider.Value:0}%";
        _badgeSlider.Value = Math.Round(SceneIconMetrics.ClampBadgeScale(badgeScale) * 100);
        _badgeValue.Text = $"{_badgeSlider.Value:0}%";
    }

    public void SetHotkeyText(string gesture) => _stashHotkeyValue.Text = gesture;

    /// <summary>改键结果回填：成功显示新组合，失败用错误色说明原因。</summary>
    public void ApplyHotkeyResult(bool success, string gesture, string error)
    {
        StopRecording();
        if (success)
        {
            SetHotkeyText(gesture);
            _status.Foreground = Theme.TextMuted;
            _status.Text = $"已改为 {gesture}";
        }
        else
        {
            _status.Foreground = Theme.DangerBrush;
            _status.Text = error;
        }
    }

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

        // 用面板真实的物理矩形找所在显示器：DIP 坐标跨不同 DPI 的屏幕没有统一比例，
        // 先用面板自己的缩放把 DIP 换成物理，再取那块屏的 DPI 换回来，才能得到正确答案。
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.MONITORINFOEX monitor;
        if (hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            if (!NativeMethods.TryGetMonitorOfRect(rect, out monitor)) return;
        }
        else if (!NativeMethods.TryGetMonitorOfPoint(CursorPoint(), out monitor)) return;

        Rect work = ToDip(monitor.rcWork, NativeMethods.DpiOfDevice(monitor.szDevice) / 96.0);
        Left = Math.Min(Math.Max(Left, work.Left + 8), Math.Max(work.Left + 8, work.Right - Width - 12));
        Top = Math.Min(Math.Max(Top, work.Top + 8), Math.Max(work.Top + 8, work.Bottom - height - 12));
    }

    private void PositionCorner()
    {
        // 跟着鼠标所在的显示器走：多屏下点哪块屏的托盘 / 胶囊，面板就出现在哪块屏，
        // 不再永远贴主屏右下角（副屏用户会以为面板「跑到别处去了」）。
        if (!NativeMethods.TryGetMonitorOfPoint(CursorPoint(), out var monitor)) return;

        // 换算必须用「目标屏」的 DPI：首次弹出时面板还在主屏，
        // 拿主屏缩放去换算副屏工作区会让面板整体偏移，甚至落到屏幕外。
        Rect work = ToDip(monitor.rcWork, NativeMethods.DpiOfDevice(monitor.szDevice) / 96.0);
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
        NativeMethods.MONITORINFOEX monitor;
        if (preferCursor)
        {
            if (!NativeMethods.TryGetMonitorOfPoint(CursorPoint(), out monitor)) return false;
        }
        else
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var rect) ||
                !NativeMethods.TryGetMonitorOfRect(rect, out monitor))
                return false;
        }

        double workHeight = monitor.rcWork.Height / (NativeMethods.DpiOfDevice(monitor.szDevice) / 96.0);
        if (_rootScroll != null) _rootScroll.MaxHeight = Math.Max(320, workHeight - 40);
        if (_sceneScroll != null) _sceneScroll.MaxHeight = Math.Max(180, workHeight * 0.45);
        return true;
    }

    private static NativeMethods.POINT CursorPoint()
    {
        System.Drawing.Point cursor = Forms.Cursor.Position;
        return new NativeMethods.POINT { X = cursor.X, Y = cursor.Y };
    }

    /// <summary>物理像素矩形 → DIP 矩形。</summary>
    private static Rect ToDip(NativeMethods.RECT area, double scale)
        => new(area.Left / scale, area.Top / scale, area.Width / scale, area.Height / scale);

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
        _status.Foreground = Theme.TextMuted;
        _status.Text = "已取消修改";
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
            _status.Foreground = Theme.TextMuted;
            _status.Text = "已取消修改";
            return;
        }

        if (IsModifierKey(key) || e.IsRepeat)
        {
            _status.Foreground = Theme.TextMuted;
            _status.Text = "继续按一个非修饰键（如 S、F2、Space）";
            return;
        }

        uint modifiers = ModifierBits();
        if ((modifiers & (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_WIN)) == 0)
        {
            _status.Foreground = Theme.DangerBrush;
            _status.Text = "快捷键至少要包含 Ctrl / Alt / Win 之一";
            return;
        }

        uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0) return;
        HotkeyChangeRequested?.Invoke(modifiers, virtualKey);
    }

    private void StartRecording()
    {
        _recording = true;
        _stashEditLabel.Text = "按下…";
        _stashEditLabel.Foreground = Theme.AccentBrush;
        _status.Foreground = Theme.TextMuted;
        _status.Text = "按下新的组合键（需含 Ctrl / Alt / Win），Esc 取消";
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

    // ---------- 布局 ----------

    private FrameworkElement BuildRoot(Button stashEdit)
    {
        var root = new Border
        {
            Background = Theme.PanelBackground,
            BorderBrush = Theme.PanelBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Effect = new DropShadowEffect
            {
                BlurRadius = 34,
                ShadowDepth = 8,
                Opacity = 0.55,
                Color = Colors.Black
            }
        };

        var stack = new StackPanel { Margin = new Thickness(20, 4, 20, 18) };
        // 顶部一条明确的拖动区；面板其余空白 / 文字处也能拖（按钮、卡片、滑块不抢）。
        stack.Children.Add(Ui.DragHandle(this));
        stack.Children.Add(BuildHeader());
        stack.Children.Add(BuildScenes());
        stack.Children.Add(Ui.Divider());
        stack.Children.Add(BuildToggles());
        stack.Children.Add(BuildMonitor());
        stack.Children.Add(BuildAppearance());
        stack.Children.Add(Ui.Divider());
        stack.Children.Add(BuildHotkeys(stashEdit));

        // 组多起来后整块面板会超过屏幕高度：整体套一层滚动，保证最下面的开关也够得着。
        // 初始值按主屏算，ShowPanel 时再按实际所在显示器重算（ApplyMonitorSizing）。
        _rootScroll = new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 40)
        };
        Ui.ApplyDarkScrollBars(_rootScroll);
        root.Child = _rootScroll;
        Ui.EnableDrag(root, this);
        return root;
    }

    private FrameworkElement BuildHeader()
    {
        var grid = new Grid { Background = Brushes.Transparent, MinHeight = 34 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = Text("任务栏收纳", 16, FontWeights.SemiBold, Theme.TextPrimary);
        title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 0);
        grid.Children.Add(title);

        var help = Ui.Id(Ui.ActionButton("说明", () => HelpRequested?.Invoke()), "panel.help");
        help.Background = Brushes.Transparent;
        help.Margin = new Thickness(0, 0, 4, 0);
        help.ToolTip = "打开使用说明：软件截图 + 操作标注";
        help.MouseEnter += (_, _) => help.Background = Theme.PanelCardHover;
        help.MouseLeave += (_, _) => help.Background = Brushes.Transparent;
        Grid.SetColumn(help, 1);
        grid.Children.Add(help);

        var close = Ui.Id(Ui.ActionButton("✕", Hide), "panel.close");
        close.Background = Brushes.Transparent;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.MouseEnter += (_, _) => close.Background = Theme.PanelCardHover;
        close.MouseLeave += (_, _) => close.Background = Brushes.Transparent;
        Grid.SetColumn(close, 2);
        grid.Children.Add(close);
        return grid;
    }

    private FrameworkElement BuildScenes()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = Text("场景", 11, FontWeights.SemiBold, Theme.TextSecondary);
        title.Margin = new Thickness(2, 0, 0, 0);
        head.Children.Add(title);
        _summary.HorizontalAlignment = HorizontalAlignment.Right;
        _summary.Margin = new Thickness(0, 0, 2, 0);
        Grid.SetColumn(_summary, 1);
        head.Children.Add(_summary);
        panel.Children.Add(head);

        _sceneList.Margin = new Thickness(0, 8, 0, 0);

        // 场景多了会把面板顶出屏幕：给列表一个高度上限并允许滚动，否则底部几行永远点不到。
        _sceneScroll = new ScrollViewer
        {
            Content = _sceneList,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(180, SystemParameters.WorkArea.Height * 0.45)
        };
        Ui.ApplyDarkScrollBars(_sceneScroll);
        panel.Children.Add(_sceneScroll);
        panel.Children.Add(_emptyHint);

        // 三个动作会自动换行，窄屏 / 大字号下也不会挤出面板。
        var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var stashAction = Ui.Id(
            Ui.ActionButton("＋ 新建场景", () => StashRequested?.Invoke(), accent: true), "panel.newScene");
        stashAction.Margin = new Thickness(0, 0, 8, 6);
        stashAction.ToolTip = "把当前显示器上可见的窗口收成一个新场景并保存，任务栏留一枚带彩色圆点的胶囊";
        actions.Children.Add(stashAction);
        var latestAction = Ui.Id(
            Ui.ActionButton("展开最近的场景", () => ExpandLatestRequested?.Invoke()), "panel.expandLatest");
        latestAction.Margin = new Thickness(0, 0, 8, 6);
        actions.Children.Add(latestAction);
        var allAction = Ui.Id(
            Ui.ActionButton("全部展开", () => ExpandAllRequested?.Invoke()), "panel.expandAll");
        allAction.Margin = new Thickness(0, 0, 8, 6);
        actions.Children.Add(allAction);
        panel.Children.Add(actions);
        return panel;
    }

    private FrameworkElement BuildToggles()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        var title = Text("开关", 11, FontWeights.SemiBold, Theme.TextSecondary);
        title.Margin = new Thickness(2, 0, 0, 0);
        panel.Children.Add(title);

        // 2×2 排布：开机自启 / 拖放打开 一行，单窗口模式 / 排除管理 一行。
        var toggles = BuildTwoColumnGrid();
        AddGridRow(toggles, _autoStartRow.Root, 0, 0);
        AddGridRow(toggles, _taskbarDropRow.Root, 0, 1);
        AddGridRow(toggles, _singleRow.Root, 1, 0);
        AddGridRow(toggles, _exclusionRow.Root, 1, 1);
        panel.Children.Add(toggles);
        return panel;
    }

    /// <summary>系统监控：开关两列排布 + 刷新间隔，默认全关。</summary>
    private FrameworkElement BuildMonitor()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        var title = Text("系统监控", 11, FontWeights.SemiBold, Theme.TextSecondary);
        title.Margin = new Thickness(2, 0, 0, 0);
        panel.Children.Add(title);

        // 两列排布：网速 + 网卡一行，CPU + 内存一行；刷新间隔仍占整行。
        var toggles = BuildTwoColumnGrid();
        AddGridRow(toggles, _monitorNetRow.Root, 0, 0);
        AddGridRow(toggles, _networkInterfaceRow.Root, 0, 1);
        AddGridRow(toggles, _monitorCpuRow.Root, 1, 0);
        AddGridRow(toggles, _monitorMemRow.Root, 1, 1);
        panel.Children.Add(toggles);

        _monitorIntervalRow.Root.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(_monitorIntervalRow.Root);
        return panel;
    }

    /// <summary>两列网格：列宽均分、行高按内容，供「开关」「系统监控」共用。</summary>
    private static Grid BuildTwoColumnGrid()
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        return grid;
    }

    private static void AddGridRow(Grid grid, FrameworkElement row, int rowIndex, int column)
    {
        row.Margin = new Thickness(column == 0 ? 0 : 6, rowIndex == 0 ? 0 : 8,
            column == 0 ? 6 : 0, 0);
        Grid.SetRow(row, rowIndex);
        Grid.SetColumn(row, column);
        grid.Children.Add(row);
    }

    private void CycleMonitorInterval()
    {
        int next = (Array.IndexOf(MonitorIntervals, _monitorInterval) + 1) % MonitorIntervals.Length;
        _monitorInterval = MonitorIntervals[next < 0 ? 0 : next];
        _monitorIntervalRow.SetSummary($"{_monitorInterval} 秒");
        MonitorIntervalRequested?.Invoke(_monitorInterval);
    }

    /// <summary>外部同步拖放开关：只更新视觉，不回调。</summary>
    public void SetTaskbarDrop(bool enabled) => _taskbarDropRow.Set(enabled);

    /// <summary>外部同步监控设置：只更新视觉，不回调。</summary>
    public void SetMonitor(bool network, bool cpu, bool memory, int intervalSeconds)
    {
        _monitorNetRow.Set(network);
        _monitorCpuRow.Set(cpu);
        _monitorMemRow.Set(memory);
        _monitorInterval = MonitorIntervals.Contains(intervalSeconds) ? intervalSeconds : 1;
        _monitorIntervalRow.SetSummary($"{_monitorInterval} 秒");
    }

    /// <summary>外部同步可选网卡列表（打开面板时刷新）；循环顺序与摘要随之更新。</summary>
    public void SetNetworkInterfaces(IReadOnlyList<NetworkInterfaceSample> interfaces)
    {
        _networkInterfaces = interfaces ?? Array.Empty<NetworkInterfaceSample>();
        UpdateNetworkInterfaceSummary();
    }

    /// <summary>外部同步当前网卡选择：空字符串表示自动。</summary>
    public void SetNetworkInterface(string id)
    {
        _networkInterfaceId = id ?? NetworkInterfaceRules.Automatic;
        UpdateNetworkInterfaceSummary();
    }

    /// <summary>打开网卡菜单前取当前各网卡瞬时网速；由 AppShell 注入，面板自己不认识采样器。</summary>
    public Func<IReadOnlyList<NetworkInterfaceChoice>> NetworkInterfaceChoicesProvider { get; set; }

    private void ShowNetworkInterfaceMenu()
    {
        if (_networkInterfacePopup.IsOpen)
        {
            _networkInterfacePopup.IsOpen = false;
            return;
        }

        BuildNetworkInterfaceMenu();
        _networkInterfacePopup.IsOpen = true;
        _networkInterfaceRefreshTimer.Start();
    }

    private void BuildNetworkInterfaceMenu()
    {
        var choices = NetworkInterfaceChoicesProvider?.Invoke() ?? Array.Empty<NetworkInterfaceChoice>();
        NetworkInterfaceChoice? defaultRoute = null;
        foreach (var choice in choices)
        {
            if (!choice.IsDefaultRoute) continue;
            defaultRoute = choice;
            break;
        }

        _networkInterfaceMenu.Children.Clear();
        _networkInterfaceSpeedLabels.Clear();

        _networkInterfaceMenu.Children.Add(BuildNetworkInterfaceRow(
            NetworkInterfaceRules.Automatic,
            "自动（跟随默认路由）",
            defaultRoute?.IsUp ?? true,
            defaultRoute?.UpBytesPerSecond ?? 0,
            defaultRoute?.DownBytesPerSecond ?? 0,
            selected: string.IsNullOrEmpty(_networkInterfaceId),
            "auto",
            out _autoNetworkSpeed));

        foreach (var choice in choices)
        {
            string name = choice.Name;
            if (choice.IsDefaultRoute) name += " · 默认";
            if (!choice.IsUp) name += "（未连接）";
            _networkInterfaceMenu.Children.Add(BuildNetworkInterfaceRow(
                choice.Id,
                name,
                choice.IsUp,
                choice.UpBytesPerSecond,
                choice.DownBytesPerSecond,
                string.Equals(choice.Id, _networkInterfaceId, StringComparison.OrdinalIgnoreCase),
                choice.Id,
                out var speedLabel));
            _networkInterfaceSpeedLabels[choice.Id] = speedLabel;
        }
    }

    /// <summary>
    /// 只更新右侧网速文字，不重建按钮行：每秒重建会让鼠标按下到抬起之间换掉控件，
    /// 点击会丢、悬停也会闪。
    /// </summary>
    private void RefreshNetworkInterfaceSpeeds()
    {
        var choices = NetworkInterfaceChoicesProvider?.Invoke() ?? Array.Empty<NetworkInterfaceChoice>();
        NetworkInterfaceChoice? defaultRoute = null;
        foreach (var choice in choices)
        {
            if (!choice.IsDefaultRoute) continue;
            defaultRoute = choice;
            break;
        }

        if (_autoNetworkSpeed != null)
        {
            _autoNetworkSpeed.Text = FormatSpeedText(defaultRoute?.IsUp ?? true,
                defaultRoute?.UpBytesPerSecond ?? 0, defaultRoute?.DownBytesPerSecond ?? 0);
        }

        foreach (var choice in choices)
        {
            if (!_networkInterfaceSpeedLabels.TryGetValue(choice.Id, out var label)) continue;
            label.Text = FormatSpeedText(choice.IsUp, choice.UpBytesPerSecond, choice.DownBytesPerSecond);
        }
    }

    private static string FormatSpeedText(bool online, double up, double down)
        => online
            ? $"↑ {SystemMetricsMath.FormatSpeed(up)}  ↓ {SystemMetricsMath.FormatSpeed(down)}"
            : "—";

    /// <summary>一行网卡：左侧勾选与名称，右侧实时上下行；点整行切换统计目标。</summary>
    private Button BuildNetworkInterfaceRow(string id, string name, bool online, double up, double down,
        bool selected, string automationSuffix, out TextBlock speedLabel)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = Text(selected ? "✓" : "", 11, FontWeights.SemiBold, Theme.AccentBrush);
        check.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(check, 0);

        var label = Text(name, 12, FontWeights.Normal, online ? Theme.TextPrimary : Theme.TextMuted);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(label, 1);

        speedLabel = Text(FormatSpeedText(online, up, down), 11, FontWeights.Normal, Theme.TextMuted);
        speedLabel.VerticalAlignment = VerticalAlignment.Center;
        speedLabel.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(speedLabel, 2);

        grid.Children.Add(check);
        grid.Children.Add(label);
        grid.Children.Add(speedLabel);

        var button = Ui.CardButton(grid, () =>
        {
            _networkInterfaceId = id;
            UpdateNetworkInterfaceSummary();
            NetworkInterfaceRequested?.Invoke(id);
            _networkInterfacePopup.IsOpen = false;
        }, null, new Thickness(8, 7, 8, 7), $"网卡 {name}");
        button.Margin = new Thickness(0, 1, 0, 1);
        return Ui.Id(button, $"panel.networkInterface.{automationSuffix}");
    }

    private void UpdateNetworkInterfaceSummary()
    {
        if (string.IsNullOrEmpty(_networkInterfaceId))
        {
            _networkInterfaceRow.SetSummary("自动");
            return;
        }

        NetworkInterfaceSample? match = null;
        foreach (var item in _networkInterfaces)
        {
            if (!string.Equals(item.Id, _networkInterfaceId, StringComparison.OrdinalIgnoreCase)) continue;
            match = item;
            break;
        }

        // 选中的网卡已拔出 / 被禁用：实际统计会回退自动，摘要要说清楚。
        if (match == null)
        {
            _networkInterfaceRow.SetSummary("已移除 · 自动");
            return;
        }
        _networkInterfaceRow.SetSummary(match.Value.IsUp ? match.Value.Name : $"{match.Value.Name}（未连接）");
    }

    /// <summary>外观：任务栏合成图标里原图标多大、角上的场景标识多大，随时可调。</summary>
    private FrameworkElement BuildAppearance()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        var title = Text("外观", 11, FontWeights.SemiBold, Theme.TextSecondary);
        title.Margin = new Thickness(2, 0, 0, 0);
        panel.Children.Add(title);

        panel.Children.Add(BuildSizeRow(
            "程序图标大小", SceneIconMetrics.DefaultAppIconScale * 100,
            SceneIconMetrics.MinAppIconScale * 100, SceneIconMetrics.MaxAppIconScale * 100,
            v => AppIconScaleRequested?.Invoke(v), out _appIconSlider, out _appIconValue,
            "标识大小", SceneIconMetrics.DefaultBadgeScale * 100,
            SceneIconMetrics.MinBadgeScale * 100, SceneIconMetrics.MaxBadgeScale * 100,
            v => SceneBadgeScaleRequested?.Invoke(v), out _badgeSlider, out _badgeValue));

        Ui.Id(_appIconSlider, "panel.appIconScale");
        Ui.Id(_badgeSlider, "panel.badgeScale");
        return panel;
    }

    /// <summary>一行并排放两组「标签 + 百分比 + 滑块」，省掉一整行高度。</summary>
    private FrameworkElement BuildSizeRow(
        string leftLabel, double leftInitial, double leftMin, double leftMax,
        Action<double> leftChanged, out Slider leftSlider, out TextBlock leftValue,
        string rightLabel, double rightInitial, double rightMin, double rightMax,
        Action<double> rightChanged, out Slider rightSlider, out TextBlock rightValue)
    {
        var grid = new Grid { Margin = new Thickness(2, 8, 2, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        var left = BuildSizeField(leftLabel, leftMin, leftMax, leftInitial, leftChanged,
            out leftSlider, out leftValue);
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var right = BuildSizeField(rightLabel, rightMin, rightMax, rightInitial, rightChanged,
            out rightSlider, out rightValue);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>一组「标签 + 百分比」标题加滑块；拖动时实时回调百分比对应的小数。</summary>
    private FrameworkElement BuildSizeField(string label, double min, double max, double initial,
        Action<double> changed, out Slider slider, out TextBlock value)
    {
        var stack = new StackPanel();

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = Text(label, 11.5, FontWeights.Normal, Theme.TextPrimary);
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 0);
        head.Children.Add(name);

        value = Text($"{initial:0}%", 11, FontWeights.SemiBold, Theme.TextPrimary);
        value.MinWidth = 30;
        value.TextAlignment = TextAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(value, 1);
        head.Children.Add(value);

        stack.Children.Add(head);

        slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0),
            Value = initial
        };
        TextBlock label2 = value;
        slider.ValueChanged += (_, e) =>
        {
            label2.Text = $"{e.NewValue:0}%";
            changed(e.NewValue / 100.0);
        };
        stack.Children.Add(slider);

        return stack;
    }

    private FrameworkElement BuildHotkeys(Button stashEdit)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        var title = Text("快捷键", 11, FontWeights.SemiBold, Theme.TextSecondary);
        title.Margin = new Thickness(2, 0, 0, 0);
        panel.Children.Add(title);
        panel.Children.Add(BuildHotkeyRow("新建场景 / 展开", _stashHotkeyValue, stashEdit));
        panel.Children.Add(_status);
        return panel;
    }

    private static FrameworkElement BuildHotkeyRow(string title, TextBlock value, Button edit)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = Text(title, 12, FontWeights.Normal, Theme.TextPrimary);
        name.Margin = new Thickness(2, 0, 0, 0);
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 0);
        grid.Children.Add(name);

        var keyCap = new Border
        {
            Background = Theme.ControlBackground,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 3, 9, 4),
            Child = value,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 8, 0)
        };
        Grid.SetColumn(keyCap, 1);
        grid.Children.Add(keyCap);

        edit.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(edit, 2);
        grid.Children.Add(edit);
        return grid;
    }

    /// <summary>场景标识的彩色圆点（有数字时带数字）；没有标识时返回 null。</summary>
    private static FrameworkElement BadgeDot(SceneBadge badge, double size)
    {
        if (badge == null) return null;
        var dot = Ui.Badge(badge, size);
        dot.Margin = new Thickness(0, 0, 6, 0);
        return dot;
    }

    private Button BuildSceneRow(StashGroupSummary group)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var texts = new StackPanel();
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
        titleLine.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = group.Expanded ? Theme.SuccessBrush : Theme.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 1, 7, 0)
        });
        var rowBadge = BadgeDot(group.Badge, 14);
        if (rowBadge != null) titleLine.Children.Add(rowBadge);
        titleLine.Children.Add(Text(string.IsNullOrEmpty(group.Name)
            ? $"场景 {group.Id} · {group.Count} 个窗口"
            : $"{group.Name} · {group.Count} 个窗口", 12.5, FontWeights.SemiBold, Theme.TextPrimary));
        texts.Children.Add(titleLine);

        var subGrid = new Grid { Margin = new Thickness(14, 2, 8, 0) };
        subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        subGrid.ColumnDefinitions.Add(new ColumnDefinition());
        subGrid.Children.Add(Text(group.State, 10.5, FontWeights.SemiBold,
            group.Expanded ? Theme.SuccessBrush : Theme.TextMuted));
        var titles = Text("· " + ChipProjection.DescribeTitles(group), 10.5, FontWeights.Normal, Theme.TextMuted);
        titles.TextTrimming = TextTrimming.CharacterEllipsis;
        titles.Margin = new Thickness(5, 0, 0, 0);
        Grid.SetColumn(titles, 1);
        subGrid.Children.Add(titles);
        texts.Children.Add(subGrid);

        Grid.SetColumn(texts, 0);
        grid.Children.Add(texts);

        int id = group.Id;
        string savedId = group.SavedId;

        // 收起 / 展开点这一行；「关闭窗口」是真的关，「编辑」只改保存的快照。
        var close = Ui.Id(
            Ui.ActionButton("关闭窗口", () => SceneCloseRequested?.Invoke(id)),
            $"panel.scene.{id}.close");
        close.Margin = new Thickness(0, 0, 6, 0);
        close.VerticalAlignment = VerticalAlignment.Center;
        close.ToolTip = "关闭这个场景自己的窗口（等于逐个点 ×）；场景胶囊保留，之后还能打开";
        Grid.SetColumn(close, 1);
        grid.Children.Add(close);

        if (!string.IsNullOrEmpty(savedId))
        {
            var edit = Ui.Id(
                Ui.ActionButton("详情", () => SavedEditRequested?.Invoke(savedId), accent: true),
                $"panel.scene.{id}.detail");
            edit.VerticalAlignment = VerticalAlignment.Center;
            edit.ToolTip = "在面板旁边打开场景详情：移除 / 追加窗口、换标识、重命名或删除；再次点击同一场景的详情可收起";
            Grid.SetColumn(edit, 2);
            grid.Children.Add(edit);
        }

        return SceneCard(grid, () => SceneToggleRequested?.Invoke(id),
            $"{group.CreatedAt:HH:mm} 新建场景 · 现在是{group.State}\n点这一行收起 / 展开",
            $"panel.scene.{id}", group.Name);
    }

    private Button BuildClosedSceneRow(SavedGroupSummary group)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var texts = new StackPanel();
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
        titleLine.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = Theme.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 1, 7, 0)
        });
        var closedBadge = BadgeDot(group.Badge, 14);
        if (closedBadge != null) titleLine.Children.Add(closedBadge);
        titleLine.Children.Add(Text(ChipProjection.ShortName(group.Name, 10),
            12.5, FontWeights.SemiBold, Theme.TextPrimary));
        texts.Children.Add(titleLine);

        var sub = Text($"{group.State} · {group.Count} 个窗口 · 点这一行打开", 10.5, FontWeights.SemiBold, Theme.TextMuted);
        sub.Margin = new Thickness(14, 2, 0, 0);
        texts.Children.Add(sub);

        Grid.SetColumn(texts, 0);
        grid.Children.Add(texts);

        string id = group.Id;
        var toggle = Ui.Id(
            Ui.ActionButton("打开", () => SavedToggleRequested?.Invoke(id), accent: true),
            $"panel.saved.{id}.open");
        toggle.Margin = new Thickness(0, 0, 6, 0);
        toggle.VerticalAlignment = VerticalAlignment.Center;
        toggle.ToolTip = "启动这个场景的软件，并摆回保存时的窗口位置";
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        var edit = Ui.Id(
            Ui.ActionButton("详情", () => SavedEditRequested?.Invoke(id)),
            $"panel.saved.{id}.detail");
        edit.VerticalAlignment = VerticalAlignment.Center;
        edit.ToolTip = "在面板旁边打开场景详情：移除 / 追加窗口、换标识、重命名或删除；再次点击同一场景的详情可收起";
        Grid.SetColumn(edit, 2);
        grid.Children.Add(edit);

        return SceneCard(grid, () => SavedToggleRequested?.Invoke(id),
            group.Titles.Count == 0
                ? "场景保存的窗口记录\n点这一行打开"
                : string.Join("\n", group.Titles.Take(6)) + "\n点这一行打开",
            $"panel.saved.{id}", group.Name);
    }

    /// <summary>场景列表卡片的共同外壳：圆角底色 + 悬停高亮 + 点整行触发。</summary>
    private static Button SceneCard(
        Grid content, Action onClick, string tooltip, string automationId, string name)
    {
        var row = Ui.CardButton(content, onClick, tooltip, new Thickness(12, 9, 10, 9), name);
        row.Margin = new Thickness(0, 6, 0, 0);
        return Ui.Id(row, automationId);
    }

    /// <summary>一行带 iOS 风格开关的条目：左侧标题 + 说明，右侧 40×24 滑动开关。</summary>
    private sealed class ToggleRow
    {
        private const double TrackWidth = 40;
        private const double TrackHeight = 24;
        private const double KnobSize = 20;

        private readonly Border _track;
        private readonly Ellipse _knob;
        private readonly Action<bool> _changed;

        public ToggleRow(string title, string hint, Action<bool> changed, string automationId)
        {
            _changed = changed;

            _knob = new Ellipse
            {
                Width = KnobSize,
                Height = KnobSize,
                Fill = Brushes.White,
                Margin = new Thickness(2),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _track = new Border
            {
                Width = TrackWidth,
                Height = TrackHeight,
                CornerRadius = new CornerRadius(TrackHeight / 2),
                Background = Theme.SwitchTrackOff,
                Child = _knob,
                VerticalAlignment = VerticalAlignment.Center
            };

            var texts = new StackPanel();
            texts.Children.Add(Text(title, 12, FontWeights.Normal, Theme.TextPrimary));
            if (!string.IsNullOrWhiteSpace(hint))
            {
                var sub = Text(hint, 10.5, FontWeights.Normal, Theme.TextMuted);
                sub.Margin = new Thickness(0, 2, 8, 0);
                texts.Children.Add(sub);
            }

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(texts, 0);
            grid.Children.Add(texts);
            Grid.SetColumn(_track, 1);
            grid.Children.Add(_track);

            Root = Ui.Id(Ui.CardButton(grid, () =>
            {
                Value = !Value;
                Apply();
                _changed(Value);
            }, null, new Thickness(12, 9, 12, 9), title), automationId);
        }

        public Button Root { get; }

        public bool Value { get; private set; }

        /// <summary>外部同步状态：只更新视觉，不再回调（避免设置时又被当成用户操作）。</summary>
        public void Set(bool value)
        {
            Value = value;
            Apply();
        }

        private void Apply()
        {
            _track.Background = Value ? Theme.SuccessBrush : Theme.SwitchTrackOff;
            _knob.HorizontalAlignment = Value ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }
    }

    /// <summary>「标题 + 当前值 + ›」的入口行：点了在面板旁边打开二级窗口（排除管理）。</summary>
    private sealed class NavRow
    {
        private readonly TextBlock _value;

        public NavRow(string title, Action onClick, string automationId)
        {
            _value = Text("", 11, FontWeights.Normal, Theme.TextMuted);
            _value.VerticalAlignment = VerticalAlignment.Center;
            _value.HorizontalAlignment = HorizontalAlignment.Right;
            // 两列布局里卡片只有半宽：摘要太长时省略，别把标题挤掉。
            _value.TextTrimming = TextTrimming.CharacterEllipsis;
            _value.Margin = new Thickness(8, 0, 6, 0);

            var chevron = Text("›", 16, FontWeights.Normal, Theme.TextMuted);
            chevron.VerticalAlignment = VerticalAlignment.Center;

            // 标题按内容宽度，摘要占剩余空间并右对齐：窄卡片下标题不会被裁。
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = Text(title, 12, FontWeights.Normal, Theme.TextPrimary);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);
            Grid.SetColumn(_value, 1);
            grid.Children.Add(_value);
            Grid.SetColumn(chevron, 2);
            grid.Children.Add(chevron);

            Root = Ui.Id(Ui.CardButton(grid, onClick, null, new Thickness(12, 9, 10, 9), title),
                automationId);
        }

        public Button Root { get; }

        public void SetSummary(string summary) => _value.Text = summary;
    }
}

/// <summary>网卡菜单的一行：名称 + 当前瞬时网速，方便判断该统计哪块网卡。</summary>
public readonly record struct NetworkInterfaceChoice(
    string Id,
    string Name,
    bool IsUp,
    bool IsDefaultRoute,
    double UpBytesPerSecond,
    double DownBytesPerSecond);
