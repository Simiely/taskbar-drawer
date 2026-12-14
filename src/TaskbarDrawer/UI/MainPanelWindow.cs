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
/// 主面板（参照 Apple HIG 的深色语义配色）：打开时置顶，贴右下角弹出。
/// 内容分三块——场景（运行中 + 已关闭，逐行收起 / 展开）、开关（iOS 风格）、新建场景热键（查看 + 录制修改）。
/// 关闭面板只隐藏，不退出程序；按 Esc 也能收起。
/// </summary>
public sealed partial class MainPanelWindow : ToolWindowBase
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
    private readonly NavRow _updateRow;
    private readonly Popup _networkInterfacePopup;
    private readonly StackPanel _networkInterfaceMenu;
    private readonly DispatcherTimer _networkInterfaceRefreshTimer;
    private readonly Dictionary<string, TextBlock> _networkInterfaceSpeedLabels = new(StringComparer.OrdinalIgnoreCase);
    private TextBlock _autoNetworkSpeed;
    private int _monitorInterval = 1;
    private string _networkInterfaceId = NetworkInterfaceRules.Automatic;
    private IReadOnlyList<NetworkInterfaceSample> _networkInterfaces = Array.Empty<NetworkInterfaceSample>();
    private readonly TextBlock _stashHotkeyValue;
    private readonly TextBlock _stashEditLabel;
    private readonly TextBlock _status;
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
        Title = "任务栏收纳";
        WindowStyle = WindowStyle.SingleBorderWindow;
        Background = Theme.PanelBackground;
        ShowInTaskbar = false;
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
            value => CommandRequested?.Invoke(new SetSingleWindowCommand(value)), "panel.singleWindow");
        _exclusionRow = new NavRow("排除管理", () => CommandRequested?.Invoke(new OpenExclusionsCommand()), "panel.exclusions");
        _exclusionRow.Root.ToolTip =
            "在右侧打开排除管理：勾选 / 添加不参与单窗口模式的应用；资源管理器是内置项，可关不可删";
        _autoStartRow = new ToggleRow("开机自启", null,
            value => CommandRequested?.Invoke(new SetAutoStartCommand(value)), "panel.autoStart");
        _taskbarDropRow = new ToggleRow("拖放打开", "拖文件到图标上打开",
            value => CommandRequested?.Invoke(new SetTaskbarDropCommand(value)), "panel.taskbarDrop");
        _taskbarDropRow.Root.ToolTip = "把文件拖到任务栏图标上，用对应应用打开";

        _monitorNetRow = new ToggleRow("网速", null,
            value => CommandRequested?.Invoke(new SetMonitorFlagCommand(MonitorKind.Network, value)), "panel.monitorNet");
        _monitorCpuRow = new ToggleRow("CPU", null,
            value => CommandRequested?.Invoke(new SetMonitorFlagCommand(MonitorKind.Cpu, value)), "panel.monitorCpu");
        _monitorMemRow = new ToggleRow("内存", null,
            value => CommandRequested?.Invoke(new SetMonitorFlagCommand(MonitorKind.Memory, value)), "panel.monitorMem");
        _monitorIntervalRow = new NavRow("刷新间隔", CycleMonitorInterval, "panel.monitorInterval");
        _monitorIntervalRow.SetSummary("1 秒");
        _networkInterfaceRow = new NavRow("网卡", ShowNetworkInterfaceMenu, "panel.networkInterface");
        _networkInterfaceRow.SetSummary("自动");
        _networkInterfaceRow.Root.ToolTip = "选择网速统计哪块网卡：弹出菜单里能看到每块网卡的实时上下行，方便判断";
        _updateRow = new NavRow("在线更新", () => CommandRequested?.Invoke(new CheckUpdateCommand()), "panel.update");
        _updateRow.SetSummary("检查更新");
        _updateRow.Root.ToolTip = "从 app-releases 检查新版本；有更新时再次点击应用";

        _networkInterfaceMenu = new StackPanel();
        _networkInterfacePopup = new Popup
        {
            AllowsTransparency = false,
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
        // 空状态文本不占位：主面板底部不再凭空多一行。
        _status.Visibility = Visibility.Collapsed;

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

    public event Action<ShellCommand> CommandRequested;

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
        var groups = running.Select(group => StateSignature.Join(new[]
        {
            group.Id.ToString(), group.CreatedAt.Ticks.ToString(), group.Count.ToString(),
            group.Expanded.ToString(), group.SavedId.ToString(), group.Name,
            group.Badge?.Color, group.Badge?.Number.ToString(), group.Badge?.Right.ToString(),
            string.Join("/", group.Titles)
        }));
        var saved = dormant.Select(group => StateSignature.Join(new[]
        {
            group.Id.ToString(), group.Name, group.Count.ToString(),
            group.Badge?.Color, group.Badge?.Number.ToString(), group.Badge?.Right.ToString(),
            string.Join("/", group.Titles)
        }));

        return StateSignature.Join(new[] { total.ToString(), running.Count.ToString() })
               + "#" + StateSignature.Concat(groups)
               + "#" + StateSignature.Concat(saved);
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

    /// <summary>把更新进展显示在「在线更新」行右侧的摘要上。</summary>
    public void SetUpdateStatus(string text)
        => _updateRow.SetSummary(string.IsNullOrWhiteSpace(text) ? "检查更新" : text);

    /// <summary>把配置里的标识比例套到滑块上（0.5 → 50%）。</summary>
    public void SetBadgeScale(double badgeScale)
    {
        _badgeSlider.Value = Math.Round(SceneIconMetrics.ClampBadgeScale(badgeScale) * 100);
        _badgeValue.Text = $"{_badgeSlider.Value:0}%";
    }

    /// <summary>底部提示统一走这里；空文案收起，避免留一块固定占位。</summary>
    private void ShowStatus(string text, Brush brush)
    {
        _status.Text = text;
        _status.Foreground = brush;
        _status.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    public void SetHotkeyText(string gesture) => _stashHotkeyValue.Text = gesture;

    /// <summary>改键结果回填：成功显示新组合，失败用错误色说明原因。</summary>
    public void ApplyHotkeyResult(bool success, string gesture, string error)
    {
        StopRecording();
        if (success)
        {
            SetHotkeyText(gesture);
            ShowStatus($"已改为 {gesture}", Theme.TextMuted);
        }
        else
        {
            ShowStatus(error, Theme.DangerBrush);
        }
    }

    // ---------- 布局 ----------

    private FrameworkElement BuildRoot(Button stashEdit)
    {
        // 原生窗口已经有边框、标题栏和关闭按钮：内容区不再画圆角外框，也不再重复标题。
        var root = new Border { Background = Theme.PanelBackground };

        var stack = new StackPanel { Margin = new Thickness(20, 13, 20, 12) };
        stack.Children.Add(BuildScenes());
        stack.Children.Add(Ui.Divider());
        stack.Children.Add(BuildToggles());
        stack.Children.Add(BuildMonitor());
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
        return root;
    }

    private FrameworkElement BuildScenes()
    {
        var panel = new StackPanel();

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = Text("场景", 11, FontWeights.SemiBold, Theme.TextSecondary);
        title.Margin = new Thickness(2, 0, 0, 0);
        head.Children.Add(title);
        _summary.HorizontalAlignment = HorizontalAlignment.Right;
        _summary.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(_summary, 1);
        head.Children.Add(_summary);

        // 「说明」从顶栏挪到场景标题右侧，省掉一整行上下空间。
        var help = Ui.Id(Ui.ActionButton("说明", () => CommandRequested?.Invoke(new OpenHelpCommand())), "panel.help");
        help.Background = Theme.PanelBackground;
        help.FontSize = 10.5;
        help.Padding = new Thickness(0);
        help.MinHeight = 0;
        help.Height = 18;
        help.VerticalAlignment = VerticalAlignment.Center;
        help.ToolTip = "打开使用说明：软件截图 + 操作标注";
        help.MouseEnter += (_, _) => help.Background = Theme.PanelCardHover;
        help.MouseLeave += (_, _) => help.Background = Theme.PanelBackground;
        Grid.SetColumn(help, 2);
        head.Children.Add(help);
        panel.Children.Add(head);

        _sceneList.Margin = new Thickness(0, 6, 0, 0);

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
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var stashAction = Ui.Id(
            Ui.ActionButton("＋ 新建场景", () => CommandRequested?.Invoke(new NewSceneCommand()), accent: true), "panel.newScene");
        stashAction.Margin = new Thickness(0, 0, 8, 6);
        stashAction.ToolTip = "把当前显示器上可见的窗口收成一个新场景并保存，任务栏留一枚带彩色圆点的胶囊";
        actions.Children.Add(stashAction);
        var latestAction = Ui.Id(
            Ui.ActionButton("展开最近的场景", () => CommandRequested?.Invoke(new ExpandLatestCommand())), "panel.expandLatest");
        latestAction.Margin = new Thickness(0, 0, 8, 6);
        actions.Children.Add(latestAction);
        var allAction = Ui.Id(
            Ui.ActionButton("全部展开", () => CommandRequested?.Invoke(new ExpandAllCommand())), "panel.expandAll");
        allAction.Margin = new Thickness(0, 0, 8, 6);
        actions.Children.Add(allAction);
        panel.Children.Add(actions);
        return panel;
    }

    private FrameworkElement BuildToggles()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var title = Text("开关", 11, FontWeights.SemiBold, Theme.TextSecondary);
        title.Margin = new Thickness(2, 0, 0, 0);
        panel.Children.Add(title);

        // 2×3 排布：开机自启 / 拖放打开，单窗口模式 / 排除管理，在线更新独占一行右侧留空。
        var toggles = BuildTwoColumnGrid();
        AddGridRow(toggles, _autoStartRow.Root, 0, 0);
        AddGridRow(toggles, _taskbarDropRow.Root, 0, 1);
        AddGridRow(toggles, _singleRow.Root, 1, 0);
        AddGridRow(toggles, _exclusionRow.Root, 1, 1);
        AddGridRow(toggles, _updateRow.Root, 2, 0);
        panel.Children.Add(toggles);
        return panel;
    }

    /// <summary>系统监控：开关两列排布 + 刷新间隔，默认全关。</summary>
    private FrameworkElement BuildMonitor()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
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

        // 刷新间隔与标识大小并排：少一行「外观」，下方不再空一块。
        var footer = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(178) });
        _monitorIntervalRow.Root.Margin = new Thickness(0, 0, 6, 0);
        footer.Children.Add(_monitorIntervalRow.Root);
        var badgeField = BuildBadgeScaleField();
        Grid.SetColumn(badgeField, 1);
        footer.Children.Add(badgeField);
        panel.Children.Add(footer);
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
        _monitorInterval = MonitorIntervalRules.Next(_monitorInterval);
        _monitorIntervalRow.SetSummary(MonitorIntervalRules.Describe(_monitorInterval));
        CommandRequested?.Invoke(new SetMonitorIntervalCommand(_monitorInterval));
    }

    /// <summary>外部同步拖放开关：只更新视觉，不回调。</summary>
    public void SetTaskbarDrop(bool enabled) => _taskbarDropRow.Set(enabled);

    /// <summary>外部同步监控设置：只更新视觉，不回调。</summary>
    public void SetMonitor(bool network, bool cpu, bool memory, int intervalSeconds)
    {
        _monitorNetRow.Set(network);
        _monitorCpuRow.Set(cpu);
        _monitorMemRow.Set(memory);
        // 配置可能被手改成非档位值（1–10 内）：显示真实秒数，别让「1 秒」和实际刷新率对不上。
        _monitorInterval = MonitorIntervalRules.Normalize(intervalSeconds);
        _monitorIntervalRow.SetSummary(MonitorIntervalRules.Describe(_monitorInterval));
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
