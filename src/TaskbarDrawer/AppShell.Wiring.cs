using System.Windows.Threading;
using TaskbarDrawer.Core;
using TaskbarDrawer.Core.Rules;
using TaskbarDrawer.Core.Threading;
using TaskbarDrawer.Interop;
using TaskbarDrawer.Platform;
using TaskbarDrawer.UI;

namespace TaskbarDrawer;

/// <summary>
/// 入口接线与窗口管理。
/// 这里只做两件事：把四个入口（托盘 / 面板 / 胶囊 / 单窗口模式）的事件接到命令上，
/// 以及管理主面板 / 详情侧窗 / 说明窗口的打开、定位与数据推送。
/// 每个订阅都就地包 <see cref="Safe"/>：<c>Changed</c> 是同步广播，UI 异常不能冒进业务调用栈。
/// </summary>
public sealed partial class AppShell
{
    /// <summary>UI 线程调度端口：内核拿它建定时器，不直接认识 Dispatcher。组合根是唯一 new 适配器的地方。</summary>
    private IUiDispatcher _ui;
    private IUiDispatcher Ui => _ui ??= new WpfUiDispatcher(Dispatcher.CurrentDispatcher);

    /// <summary>
    /// 建服务并接上它们的内部事件。顺序即依赖：设置 → 图标 → 收纳 → 场景 → 场景写入口 → 剪枝定时器。
    /// </summary>
    private void WireServices()
    {
        _settings = AppSettings.Load();
        // 设置写不进去不能静默：下次启动会回到旧值，必须当场告诉用户（与场景快照同一策略）。
        _settings.SaveFailed += message => Safe("settings.save", () =>
            _dispatcher.BeginInvoke(new Action(() => Feedback(message)), DispatcherPriority.Background));

        // 程序图标大小不再提供控制项，合成图标统一用默认比例。
        _sceneIcons = new SceneIconPainter(SceneIconMetrics.DefaultAppIconScale, _settings.SceneBadgeSize);
        _stash = new StashAllService(_sceneIcons);
        // Changed 是同步广播：UI 构建一旦抛异常，会沿「业务方法 → RunRules → 入口 Safe」冒泡，
        // 结果是状态已改、界面没刷、日志还记在错误的 scope 上。隔离必须在订阅处收口。
        _stash.Changed += () => Safe("surface", RequestSurfaceUpdate);

        // 场景：收纳时立刻抓快照落盘，之后可一键关闭 / 还原，跨启动保留。
        _workspace = new WorkspaceService();
        // 写盘失败不能静默：场景还在内存里能用，但重启就会丢，必须当场告诉用户。
        // 延后一拍再提示：失败往往发生在「已收起 / 已改名」的成功提示之前，同步弹会被覆盖。
        _workspace.SaveFailed += message => Safe("workspace.save", () =>
            _dispatcher.BeginInvoke(new Action(() => Feedback(message)), DispatcherPriority.Background));
        // 构造函数里的旧数据迁移等这里订阅完再落盘：写失败才能通过 SaveFailed 提示用户。
        _workspace.PersistPendingMigrations();

        // 场景的写操作只走这一个入口：快照与运行时组的名字 / 标识 / 关联不会各改一边。
        _scenes = new SceneService(_workspace, _stash);

        // 窗口销毁 / 显示 / 隐藏的事件订阅：两个定时器的分工从这里分开——
        //   事件（150 ms 合并）负责「状态变了要立刻看见」；
        //   定时器（5 s）只做两件没法订阅的事：图标重贴（WM_SETICON 不产生事件）和整体兜底。
        _windowEvents = new WindowEventWatcher();
        _windowEvents.Changed += (hwnd, _) => Safe("watch", () => OnWindowEvent(hwnd));

        _eventPrune = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(EventFlushMs)
        };
        _eventPrune.Tick += (_, _) => Safe("prune.event", FlushWindowEvents);

        // 被收纳的窗口如果被外部还原 / 关闭，计数要跟着变，不能让胶囊一直显示旧数字。
        _pruneTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _pruneTimer.Tick += (_, _) => Safe("prune", () =>
        {
            if (_disposed) return;
            if (_stash.Count > 0)
            {
                // 兜底对账：钩子装不上 / 漏事件时（进程刚起来、权限不足）仍然会更新。
                _stash.Prune();
                // 应用换图标（浏览器切页面换 favicon）没有任何事件可订阅，只能定期补。
                _stash.ReapplyIcons();
            }
            // 新窗口事件只给一次机会：Electron / Qt 程序常在标题就绪前就 SHOW，
            // 那一次会被准入过滤挡掉，之后不再有事件，成员就永久掉出组。
            // 所以只要「有展开场景缺成员」就兜底对账，不依赖钩子是否装上。
            if (_windowShownHook == IntPtr.Zero || HasMissingMembers())
                Safe("reattach.scan", ReattachVisibleCandidates);
            // 兜底落盘：隐藏集合变化的第一时间由 UpdateSurface 写，这里只补外部还原 / 关闭。
            WindowRecovery.Save(_stash.Items);
        });
        _pruneTimer.Start();
    }

    /// <summary>单窗口模式：只把开关状态和「哪个场景算一个窗口」的判定接进来。</summary>
    private void WireSingleWindow()
    {
        _single = new SingleWindowMode(Ui);
        // 排除列表（默认只有资源管理器）；面板的「排除管理」里勾选 / 增删，改完立刻生效。
        _single.Exclusions = _settings.Exclusions();
        // 打开开关时这块屏幕上没有可接管的窗口：提示用户，而不是默默什么都不做。
        _single.NoCandidateOnScreen += () => Safe("single.none", () =>
            Feedback("这块屏幕上没有可接管的窗口"));
        // 让单窗口模式认识场景：同一场景展开的窗口当成一个整体，而不是互斥的多个窗口。
        _single.GroupOf = hwnd => _stash.GroupIdOf(hwnd);
        // 场景应用的辅助窗口（微信图片查看器 / 小程序宿主）同进程或子进程，按所属场景处理。
        _single.GroupOfRelated = hwnd => ProcessSceneLink.GroupOf(hwnd, _stash.Items);
        // 场景只属于它自己的那块屏幕（收纳时确定，拖动成员不改变）：本屏事件只处理本屏的场景。
        _single.GroupScreen = groupId => _stash.MonitorOfGroup(groupId);
        // 场景成员的程序关掉又重开：先认回场景再判定，避免「刚打开的程序把整个场景收走」。
        _single.ClaimForeground = hwnd => _scenes.TryReattach(hwnd);
        // 切到别的场景 / 别的窗口时，本屏的其它场景整组收回（场景是整体，成员拖到哪都一起收）。
        _single.CollapseGroup = groupId => _stash.StashGroup(groupId, source: "single");
        _single.Applied += count => Safe("single.applied", () =>
        {
            if (count > 0) _tray?.SetStatus($"单窗口模式：已收起 {count} 个窗口");
        });
    }

    /// <summary>
    /// 系统监控：每秒读 CPU / 内存 / 网速，交给胶囊层排在场景胶囊前面。
    /// 默认全关，面板里勾选后才启动定时器；任何读取异常都由服务吞掉，不影响收纳。
    /// </summary>
    private void WireSystemMonitor()
    {
        _metricsReader = new Win32SystemMetricsReader();
        Mark("monitor.reader");
        _metrics = new SystemMetricsService(_metricsReader);
        Mark("monitor.service");
        // 采样已移到后台线程；这里只把最新快照低优先级投递到 UI，不阻塞采样循环。
        _metrics.Updated += metrics => Safe("metrics.update", () =>
        {
            if (_disposed) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_disposed) Safe("metrics.publish", () => PublishStats(metrics));
                }), DispatcherPriority.Background);
            }
            catch { /* 退出过程中 Dispatcher 已关闭，丢弃这一帧 */ }
        });
        ApplyMonitorSettings();
        Mark("monitor.apply");
    }

    /// <summary>面板勾选 / 改间隔后调用：立即生效，不用重启。</summary>
    private void ApplyMonitorSettings()
    {
        _metrics.IntervalSeconds = _settings.MonitorIntervalSeconds;
        _metrics.PreferredNetworkInterface = _settings.MonitorNetworkInterface;
        _metrics.Enabled = MonitorAny;
        Mark("monitor.enable");
        // 启动瞬间还没有基线，Current 全是 0：这次发布只会把一排 0 画上屏（实测 246–253ms，
        // [startup] monitor.publish，三次采样），而首轮采样在后台约 200ms 后就绪并会自己推真值。
        // 没有基线就不发布，胶囊等真值上屏。
        if (_metrics.HasBaseline) PublishStats(_metrics.Current);
        Mark("monitor.publish");
    }

    /// <summary>把一次采样推给胶囊层：横 / 竖两套文案与分段着色一起给，阈值判断只留在一处。</summary>
    private void PublishStats(SystemMetrics metrics)
    {
        var (text, segments) = MonitorPresentation.Horizontal(metrics, _settings);
        var (verticalText, verticalSegments) = MonitorPresentation.Vertical(metrics, _settings);
        _chips.SetStats(MonitorAny, text, MonitorPresentation.WidthText(_settings), MonitorPresentation.Tooltip,
            verticalText, segments, verticalSegments);
    }

    private void SetMonitorSetting(Action<AppSettings> change)
    {
        change(_settings);
        _settings.Save();
        ApplyMonitorSettings();
        _panel.SetMonitor(_settings.MonitorNetwork, _settings.MonitorCpu, _settings.MonitorMemory,
            _settings.MonitorIntervalSeconds);
        _panel.SetNetworkInterface(_settings.MonitorNetworkInterface);
    }

    /// <summary>面板打开时刷新可选网卡：网卡可能刚插入 / 拔出，列表不能一直是启动时那份。</summary>
    private void RefreshNetworkInterfaces()
    {
        if (_panel == null || _metricsReader == null) return;
        var interfaces = _metricsReader.ReadNetworkInterfaces();
        // 顺便建立瞬时网速基线：用户点「网卡」时菜单里就能看到每秒变化。
        _networkInterfaceSpeeds.Sample(interfaces, DateTime.UtcNow);
        _panel.SetNetworkInterfaces(interfaces);
        _panel.SetNetworkInterface(_settings.MonitorNetworkInterface);
    }

    /// <summary>网卡菜单数据：每块网卡的实时上下行 + 哪块是自动选择会用的默认路由。</summary>
    private IReadOnlyList<NetworkInterfaceChoice> BuildNetworkInterfaceChoices()
    {
        if (_metricsReader == null) return Array.Empty<NetworkInterfaceChoice>();

        var interfaces = _metricsReader.ReadNetworkInterfaces();
        int defaultIndex = interfaces.Count == 0 ? 0 : _metricsReader.ReadDefaultRouteInterfaceIndex();
        var defaultRoute = NetworkInterfaceRules.Pick(interfaces, defaultIndex, NetworkInterfaceRules.Automatic);
        var speeds = _networkInterfaceSpeeds.Sample(interfaces, DateTime.UtcNow);

        var choices = new List<NetworkInterfaceChoice>(speeds.Count);
        foreach (var speed in speeds)
        {
            bool isDefault = defaultRoute != null &&
                string.Equals(speed.Id, defaultRoute.Value.Id, StringComparison.OrdinalIgnoreCase);
            choices.Add(new NetworkInterfaceChoice(speed.Id, speed.Name, speed.IsUp, isDefault,
                speed.UpBytesPerSecond, speed.DownBytesPerSecond));
        }
        return choices;
    }

    private bool MonitorAny => _settings.MonitorCpu || _settings.MonitorMemory || _settings.MonitorNetwork;

    /// <summary>任务栏胶囊：左键走规则入口，右键是三个显式命令。</summary>
    private void WireChips()
    {
        _chips = new TaskbarChipLayer(Ui);
        _chips.Clicked += entry => Safe("chip.click", () => OnChipClicked(entry));
        _chips.RenameSceneRequested += entry => Safe("chip.renameScene", () => RenameSavedGroup(entry.SavedId));
        _chips.CloseWindowsRequested += entry =>
            Safe("chip.closeScene", () => DissolveScene(entry.SavedId, keepSnapshot: true));
        _chips.DissolveSceneRequested += entry =>
            Safe("chip.dissolveScene", () => DissolveScene(entry.SavedId, keepSnapshot: false));
        _chips.ShowPanelRequested += () => Safe("chip.panel", OpenPanel);
    }

    /// <summary>
    /// 消息专用窗口 + 热键宿主。胶囊会随场景增删，不能拿它的句柄当宿主。
    /// 顺带做两件启动兜底：回收上次被强杀时遗留的隐藏窗口、清理失效的窗口图标句柄。
    /// </summary>
    private void WireHotkeyHost()
    {
        _messageHost = CreateMessageHost();
        _hotkeys = new HotkeyManager(_messageHost.Handle, _messageHost);
        _hotkeys.Pressed += OnHotkeyPressed;

        // 上次如果是被强杀 / 断电结束的，这里把还处在隐藏状态的窗口交回任务栏；
        // 强杀时来不及还原窗口图标，也要清掉失效句柄（任务栏图标空白 / 残留圆点）。
        // 这两件都是「上次没退干净」的兜底，与首帧无关：实测它们占了启动 hotkey 阶段
        // 1746ms（40 次采样中位，见 [startup] 日志），挡在启动路径上等于白等。
        // 放到消息循环空闲时执行，启动感知时间直接省掉这一段。
        _dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            int recovered = 0;
            Safe("recovery", () => recovered = WindowRecovery.Recover());

            int cleared = 0;
            Safe("icons.cleanup", () => cleared = NativeMethods.ClearStaleWindowIcons());

            // 这条是「延后兜底真的跑了」的证据：没有它，就分不清「执行了但没事可做」和「根本没执行」。
            Diagnostics.Info("startup", $"延后兜底完成 恢复={recovered} 清理图标={cleared}");
        }));
    }

    /// <summary>托盘：菜单动作全部是显式命令，不进规则层。</summary>
    private void WireTray()
    {
        _tray = new TrayService();
        // 每个入口都过 Safe：托盘 / 面板的菜单点击是用户随时会触发的路径，
        // 一次局部失败不应该把整个常驻进程带走（退出路径本身不包）。
        _tray.OpenPanelRequested += () => Safe("tray.panel", OpenPanel);
        _tray.ToggleSingleWindowRequested += () => Safe("tray.toggleSingle", () => SetSingleWindowMode(!_single.Enabled));
        _tray.StashRequested += () => Safe("tray.stash", () => NewScene());
        _tray.ExpandLatestRequested += () => Safe("tray.expandLatest", () => ExpandLatest());
        _tray.SceneRequested += id => Safe("tray.scene", () => ToggleScene(id, "tray"));
        _tray.ExpandAllRequested += () => Safe("tray.expandAll", () => ExpandAll());
        _tray.SingleWindowRequested += value => Safe("tray.singleWindow", () => SetSingleWindowMode(value));
        _tray.AutoStartRequested += value => Safe("tray.autoStart", () => SetAutoStart(value));
        _tray.ExitRequested += Exit;
        _tray.RestartElevatedRequested += () => Safe("tray.elevate", RestartElevated);
        _tray.CheckUpdateRequested += () => Safe("tray.update", () => _ = CheckForUpdateAsync());
        // 已经是管理员就没有「提权重启」的必要，菜单项只对普通权限实例显示。
        _tray.SetElevated(NativeMethods.IsCurrentProcessElevated);
        _tray.SetVersion(InformationalVersion);
    }

    /// <summary>入口固定两个，流程写在 RuleSet.CreateDefault() 里，运行期只读。</summary>
    private void WireRules()
    {
        _rules = RuleSet.CreateDefault();
        _runner = CreateRuleRunner();
    }

    /// <summary>主面板：开关、场景行、快捷键录制、外观滑块。</summary>
    private void WirePanel()
    {
        _panel = new MainPanelWindow();
        _panel.SetVersion(ShortVersion);
        // 面板位置跨启动记忆：上次关在哪，下次就开在哪。
        if (_settings.HasPanelPosition)
            _panel.SavedPosition = (_settings.PanelLeft, _settings.PanelTop);
        _panel.PositionChanged += (left, top) => Safe("panel.position", () =>
        {
            _settings.PanelLeft = left;
            _settings.PanelTop = top;
            _settings.HasPanelPosition = true;
            _settings.Save();
        });
        _panel.CommandRequested += command => Safe("panel.command", () => ExecuteCommand(command));
        // 详情窗跟着面板走：面板收起（原生 ✕ / Esc）时一起关掉，不留一个孤立的侧窗。
        _panel.IsVisibleChanged += (_, e) =>
        {
            if (!(bool)e.NewValue) Safe("panel.hide", () =>
            {
                _single.SuspendTemporarily(500, "收起主面板");
                CloseSceneEditor();
                CloseExclusionManager();
            });
        };
        _panel.NetworkInterfaceChoicesProvider = BuildNetworkInterfaceChoices;
    }

    /// <summary>打开主面板（已经打开就置前）：托盘双击 / 胶囊「打开主面板」/ 二次启动都走这里。</summary>
    private void OpenPanel()
    {
        if (_disposed || _panel == null) return;
        bool wasVisible = _panel.IsVisible;
        // 打开自己的面板时 Windows 可能把前台给另一个进程的窗口（本程序窗口被 SKIPOWNPROCESS
        // 挡住，那个事件却会被单窗口模式收到），结果「点一下面板，别的场景全被收了」。
        // 本程序 UI 操作期间暂停单窗口模式，走完再恢复。
        _single.SuspendTemporarily(600, "打开主面板");
        UpdateSurface();
        // 网卡可能已经增删：每次打开面板都重新枚举，摘要和循环顺序才是当下的。
        Safe("panel.networkInterfaces", RefreshNetworkInterfaces);
        _panel.ShowPanel();
        if (!wasVisible) Feedback("主面板已打开");
    }

    /// <summary>打开说明窗口（软件截图 + 标注）；已经开着就置前。</summary>
    private void ShowHelp()
    {
        if (_disposed) return;
        if (_helpWindow != null)
        {
            try { _helpWindow.Activate(); } catch { /* 窗口可能正在关闭 */ }
            return;
        }

        _single.SuspendTemporarily(600, "打开说明窗");
        var help = new HelpWindow();
        help.Closed += (_, _) =>
        {
            _single.SuspendTemporarily(500, "关闭说明窗");
            if (ReferenceEquals(_helpWindow, help)) _helpWindow = null;
        };
        _helpWindow = help;

        try
        {
            if (_panel != null && _panel.IsVisible) help.Owner = _panel;
            help.Show();
            help.UpdateLayout();
            if (_panel != null) help.PlaceOnMonitorOf(_panel);
        }
        catch (Exception ex)
        {
            Diagnostics.Write("help", ex);
            if (ReferenceEquals(_helpWindow, help)) _helpWindow = null;
            try { help.Close(); } catch { }
        }
    }

    /// <summary>
    /// 场景详情：贴在主面板旁边的非模态窗口，移除 / 追加 / 重命名 / 删除都在里面完成。
    /// 同一场景再次点详情 = 收起；点另一个场景 = 切换内容并置前。
    /// 移除和追加会同时同步运行中的场景，不需要关掉再打开。
    /// </summary>
    private void OpenSceneEditor(string savedId)
    {
        if (_disposed) return;
        if (_workspace.Find(savedId) == null)
        {
            Feedback("场景已经不存在");
            RequestSurfaceUpdate();
            return;
        }

        // 同一场景再次点「详情」= 收起弹窗；点另一个场景才切内容并置前。
        // 外层卡片的 toggle 已由 Ui.CardButton 按点击源挡住，这里只管详情窗自己。
        if (_sceneEditor != null && SceneEdit.ShouldCloseEditor(_sceneEditorId, savedId))
        {
            CloseSceneEditor();
            return;
        }

        // 已经开着：直接把内容切到新场景并置前，不再叠一个新窗口。
        if (_sceneEditor != null)
        {
            _sceneEditorId = savedId;
            RefreshSceneEditor();
            _single.SuspendTemporarily(600, "切换到场景详情");
            try { _sceneEditor.Activate(); } catch { /* 窗口可能正在关闭 */ }
            if (_panel != null) _sceneEditor.PlaceBeside(_panel);
            return;
        }

        _single.SuspendTemporarily(800, "打开场景详情");
        // 与排除管理互斥：两扇侧窗贴的是面板同一侧，同时开着会互相遮挡。
        CloseExclusionManager();

        var editor = new SceneEditorWindow();
        editor.SetPalette(_settings.BadgePalette());
        editor.SetTaskbarCombined(TaskbarOverlay.IsCombined);
        editor.CommandRequested += command => Safe("sceneEditor.command", () => ExecuteCommand(command));
        editor.Closed += (_, _) =>
        {
            _single.SuspendTemporarily(500, "关闭场景详情");
            if (!ReferenceEquals(_sceneEditor, editor)) return;
            _sceneEditor = null;
            _sceneEditorId = null;
        };

        _sceneEditor = editor;
        _sceneEditorId = savedId;
        RefreshSceneEditor();

        try
        {
            // 隐藏的窗口不能当 Owner；面板可见时挂上，保证详情始终跟着面板的层级。
            if (_panel != null && _panel.IsVisible) editor.Owner = _panel;
            editor.Show();
            editor.UpdateLayout();
            if (_panel != null) editor.PlaceBeside(_panel);
        }
        catch (Exception ex)
        {
            Diagnostics.Write("scene editor", ex);
            CloseSceneEditor();
        }
    }

    /// <summary>关闭详情窗；先摘引用再关，避免 Closed 里再次走刷新。</summary>
    private void CloseSceneEditor()
    {
        var editor = _sceneEditor;
        _sceneEditor = null;
        _sceneEditorId = null;
        if (editor == null) return;
        _single.SuspendTemporarily(500, "关闭场景详情");
        try { editor.Close(); } catch { /* 窗口可能已经在关闭 */ }
    }

    /// <summary>把最新场景详情 + 全部可追加窗口推给详情窗；场景被删除时自动关闭。</summary>
    private void RefreshSceneEditor()
    {
        var editor = _sceneEditor;
        if (editor == null || string.IsNullOrEmpty(_sceneEditorId)) return;

        var detail = _scenes.Detail(_sceneEditorId);
        if (detail == null)
        {
            CloseSceneEditor();
            return;
        }

        int runningGroupId = _stash.GroupIdOfSaved(detail.Id);
        editor.Reload(detail, runningGroupId, BuildAppendableWindows(detail, runningGroupId));
        // 一行诊断：详情窗里「已打开」曾因调用方不传 openKeys 而恒为 0，这里留痕便于核对。
        Diagnostics.Info("scene",
            $"详情刷新 {detail.Name} 打开={detail.Windows.Count(window => window.IsOpen)}/{detail.Windows.Count}");
    }

    /// <summary>
    /// 排除管理：贴在主面板右侧的非模态窗口；已经开着就置前并刷新。
    /// 勾选 / 删除 / 添加都立刻落盘并推给单窗口模式，不需要关掉面板重开。
    /// </summary>
    private void OpenExclusionManager()
    {
        if (_disposed) return;

        if (_exclusionWindow != null)
        {
            _single.SuspendTemporarily(500, "打开排除管理");
            RefreshExclusionManager();
            try { _exclusionWindow.Activate(); } catch { /* 窗口可能正在关闭 */ }
            if (_panel != null && _panel.IsVisible) _exclusionWindow.PlaceBeside(_panel);
            return;
        }

        _single.SuspendTemporarily(800, "打开排除管理");
        // 两扇侧窗贴的是面板同一侧，同时开着必然叠在一起：留一个就好。
        CloseSceneEditor();

        var window = new ExclusionWindow();
        window.CommandRequested += command => Safe("exclusions.command", () => ExecuteCommand(command));
        window.Closed += (_, _) =>
        {
            _single.SuspendTemporarily(500, "关闭排除管理");
            if (ReferenceEquals(_exclusionWindow, window)) _exclusionWindow = null;
        };

        _exclusionWindow = window;
        RefreshExclusionManager();

        try
        {
            // 隐藏的窗口不能当 Owner；面板可见时挂上，保证排除管理始终跟着面板的层级。
            if (_panel != null && _panel.IsVisible) window.Owner = _panel;
            window.Show();
            window.UpdateLayout();
            if (_panel != null) window.PlaceBeside(_panel);
            window.ExpandPicker();
            window.Activate();
        }
        catch (Exception ex)
        {
            Diagnostics.Write("exclusion manager", ex);
            CloseExclusionManager();
        }
    }

    /// <summary>关闭排除管理；先摘引用再关，避免 Closed 里再次走刷新。</summary>
    private void CloseExclusionManager()
    {
        var window = _exclusionWindow;
        _exclusionWindow = null;
        if (window == null) return;
        _single.SuspendTemporarily(500, "关闭排除管理");
        try { window.Close(); } catch { /* 窗口可能已经在关闭 */ }
    }

    /// <summary>把最新排除列表推给单窗口模式 / 面板摘要 / 排除管理窗（开着时才刷新窗口）。</summary>
    private void RefreshExclusionManager()
    {
        if (_disposed) return;
        var rules = _settings.Exclusions();
        _single.Exclusions = rules;
        _panel?.SetExclusionSummary(rules[0].Enabled, rules.Count - 1);

        // 候选列表要枚举全系统顶层窗口：实测启动时这一步 410–582ms（[startup] panel.post，三次采样）。
        // 排除窗口没打开时没人看这份候选，算出来纯属白等；真正要展示时再建。
        if (_exclusionWindow == null)
        {
            Diagnostics.Info("exclusions",
                $"刷新 规则={rules.Count}(资源管理器={(rules[0].Enabled ? "排除" : "不排除")}) 候选=窗口未打开");
            return;
        }

        var candidates = BuildExclusionCandidates(rules);
        // 候选数是「添加已打开的窗口」能不能用的唯一指标：用户复测时只看这一行。
        Diagnostics.Info("exclusions",
            $"刷新 规则={rules.Count}(资源管理器={(rules[0].Enabled ? "排除" : "不排除")}) 候选={candidates.Count}");
        _exclusionWindow.Reload(rules, candidates);
    }

    /// <summary>
    /// 「添加已打开的窗口」的候选：按应用聚合，一个应用一行。
    /// 资源管理器由内置项覆盖，不再出现在候选里。
    /// </summary>
    private IReadOnlyList<ExclusionCandidate> BuildExclusionCandidates(
        IReadOnlyList<WindowExclusion> rules)
    {
        var apps = new Dictionary<string, CandidateBuilder>(StringComparer.OrdinalIgnoreCase);
        foreach (var window in _workspace.EnumerateWindows())
        {
            string path = window.ExePath ?? "";
            string name = WindowExclusion.NormalizeProcessName(window.ProcessName);
            if (name.Length == 0) name = WindowExclusion.FileNameOf(path);
            if (name.Length == 0 && path.Length == 0) continue;
            if (string.Equals(name, WindowExclusion.ExplorerProcess, StringComparison.OrdinalIgnoreCase))
                continue;

            string key = path.Length > 0 ? WindowIdentity.NormalizePath(path) : name;
            if (!apps.TryGetValue(key, out var builder))
            {
                builder = new CandidateBuilder(path, name);
                apps[key] = builder;
            }
            builder.Count++;
        }

        return apps.Values
            .Select(builder => new ExclusionCandidate
            {
                Path = builder.Path,
                ProcessName = builder.Name,
                DisplayName = WindowExclusion.DisplayNameOf(builder.Path, builder.Name),
                WindowCount = builder.Count,
                Excluded = WindowExclusion.MatchesAny(rules, false, builder.Path, builder.Name)
            })
            .OrderBy(candidate => candidate.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    /// <summary>候选聚合的中间状态：同一个应用只保留第一份路径与窗口计数。</summary>
    private sealed class CandidateBuilder
    {
        public CandidateBuilder(string path, string name)
        {
            Path = path;
            Name = name;
        }

        public string Path { get; }
        public string Name { get; }
        public int Count { get; set; }
    }

    /// <summary>
    /// 这块屏幕上的全部窗口：可追加的排在前面；已在当前场景 / 属于其它场景的也列出来，
    /// 只是按钮禁用并说明原因。场景没有窗口时按全部屏幕处理。
    /// </summary>
    private IReadOnlyList<AppendableWindowItem> BuildAppendableWindows(SavedGroupDetail detail, int runningGroupId)
    {
        string monitor = SceneMonitor(detail.Id);
        // 两种键都登记：宽松身份键（应用 + 类名 + 标题）能区分同程序的不同窗口类型，
        // 旧快照没有身份字段时退回 exe + 标题键。位次是相对量、两边不是同一批窗口，
        // 所以这里不用它——只用标题这一层的弱信号，与配对的第一级不冲突。
        var savedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var window in detail.Windows)
        {
            string loose = WindowIdentity.LooseKey(
                window.AppId, window.ClassName, window.Title);
            if (loose.Length > 0) savedKeys.Add(loose);
            string key = SceneEdit.Key(window.ExePath, window.Title);
            if (key.Length > 0) savedKeys.Add(key);
        }

        bool InSnapshot(WindowSnapshot window)
        {
            string loose = WindowIdentity.LooseKey(
                WindowIdentity.AppId(null, window.ExePath), window.ClassName, window.Title);
            if (loose.Length > 0 && savedKeys.Contains(loose)) return true;
            return savedKeys.Contains(SceneEdit.Key(window.ExePath, window.Title));
        }

        var list = new List<AppendableWindowItem>();
        foreach (var window in _workspace.EnumerateWindows())
        {
            if (monitor != null && window.MonitorDevice != null &&
                !DisplayRules.BelongsTo(monitor, window.MonitorDevice))
                continue;

            int owner = _stash.GroupIdOf(window.Handle);
            bool inOtherScene = owner != 0 && owner != runningGroupId;
            bool inScene = !inOtherScene &&
                           (owner == runningGroupId && owner != 0 ||
                            owner == 0 && runningGroupId == 0 && InSnapshot(window));

            list.Add(new AppendableWindowItem
            {
                Handle = window.Handle.ToInt64(),
                Title = window.Title,
                ProcessName = window.ProcessName,
                Minimized = window.Minimized,
                InScene = inScene,
                InOtherScene = inOtherScene
            });
        }

        return list
            .OrderBy(item => item.CanAppend ? 0 : 1)
            .ThenBy(item => item.ProcessName)
            .ThenBy(item => item.Title)
            .ToArray();
    }

    /// <summary>场景属于哪块屏幕：运行组优先用实测，已关闭的用快照记录。</summary>
    private string SceneMonitor(string savedId)
    {
        var saved = _workspace.Find(savedId);
        if (saved == null) return null;
        int groupId = _stash.GroupIdOfSaved(savedId);
        return groupId != 0 ? _stash.MonitorOfGroup(groupId) : _workspace.MonitorOfSaved(saved);
    }
}
