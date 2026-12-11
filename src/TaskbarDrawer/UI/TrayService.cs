using System.Drawing;
using System.Text;
using TaskbarDrawer.Core;
using TaskbarDrawer.Interop;
using Forms = System.Windows.Forms;

namespace TaskbarDrawer.UI;

/// <summary>
/// 托盘常驻：NotifyIcon + 深色右键菜单。
/// 菜单动作只抛事件，真正的状态留在 AppShell，避免两套状态。
/// 左键单击切换单窗口模式，双击打开主面板。
/// 图标随模式切换：普通模式是应用图标，单窗口模式在右下角加一枚「1」角标。
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.Timer _clickTimer;
    private readonly Forms.Timer _promotionTimer;
    private int _promotionAttempts;
    private bool _singleClickPending;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _openPanel;
    private readonly Forms.ToolStripMenuItem _stashItem;
    private readonly Forms.ToolStripMenuItem _expandLatest;
    private readonly Forms.ToolStripMenuItem _sceneMenu;
    private readonly Forms.ToolStripMenuItem _expandAll;
    private readonly Forms.ToolStripMenuItem _singleWindow;
    private readonly Forms.ToolStripMenuItem _autoStart;
    private readonly Forms.ToolStripMenuItem _restartElevated;
    private readonly Forms.ToolStripMenuItem _update;
    private readonly Forms.ToolStripMenuItem _version;
    private readonly Icon _normalIcon;
    private readonly Icon _singleWindowIcon;
    private readonly List<IntPtr> _iconHandles = new();
    private bool _disposed;

    /// <summary>上一次场景菜单的内容签名：没变化就不重建菜单项。</summary>
    private string _sceneSignature;

    /// <summary>菜单开着时收到的场景变化：等菜单关闭后再重建。</summary>
    private IReadOnlyList<StashGroupSummary> _pendingScenes = Array.Empty<StashGroupSummary>();

    private bool _sceneDirty;

    public TrayService()
    {
        // 深色渲染器必须同时挂到 ToolStripManager 上，否则「按场景切换」这类子菜单仍是白底。
        var renderer = new DarkMenuRenderer();
        Forms.ToolStripManager.Renderer = renderer;
        _menu = new Forms.ContextMenuStrip
        {
            Renderer = renderer,
            Font = new Font("Microsoft YaHei UI", 9f)
        };

        // 单窗口模式放在最上面并占两行高度：它是最常用的模式开关，做成一条醒目的横条。
        _singleWindow = new TallMenuItem("单窗口模式")
        {
            CheckOnClick = true,
            ToolTipText = "开启后，切换到某个窗口时其余窗口会自动最小化；关闭后恢复系统默认行为"
        };
        _singleWindow.Click += (_, _) => SingleWindowRequested?.Invoke(_singleWindow.Checked);
        _menu.Items.Add(_singleWindow);

        _menu.Items.Add(new Forms.ToolStripSeparator());

        _openPanel = new Forms.ToolStripMenuItem("打开主面板");
        _openPanel.Click += (_, _) => OpenPanelRequested?.Invoke();
        _menu.Items.Add(_openPanel);

        _menu.Items.Add(new Forms.ToolStripSeparator());

        // 实际动作是把「此刻当前显示器上所有未归入场景的窗口」收成一个新场景。
        _stashItem = new Forms.ToolStripMenuItem("新建场景（收起当前显示器上的窗口）")
        {
            ToolTipText = "把这块屏幕上的窗口收成一个新场景并保存；可以反复新建，之前的场景不会丢"
        };
        _stashItem.Click += (_, _) => StashRequested?.Invoke();
        _menu.Items.Add(_stashItem);

        _expandLatest = new Forms.ToolStripMenuItem("展开最近的场景");
        _expandLatest.Click += (_, _) => ExpandLatestRequested?.Invoke();
        _menu.Items.Add(_expandLatest);

        _sceneMenu = new Forms.ToolStripMenuItem("按场景切换");
        _menu.Items.Add(_sceneMenu);

        _expandAll = new Forms.ToolStripMenuItem("全部展开");
        _expandAll.Click += (_, _) => ExpandAllRequested?.Invoke();
        _menu.Items.Add(_expandAll);

        _menu.Items.Add(new Forms.ToolStripSeparator());

        _autoStart = new Forms.ToolStripMenuItem("开机自启")
        {
            CheckOnClick = true,
            ToolTipText = "写入当前用户的 Run 项，默认关闭"
        };
        _autoStart.Click += (_, _) => AutoStartRequested?.Invoke(_autoStart.Checked);
        _menu.Items.Add(_autoStart);

        // 管理员程序的窗口（HiBit 之类）只有同级进程才能隐藏，普通权限实例收不进去。
        _restartElevated = new Forms.ToolStripMenuItem("以管理员身份重启")
        {
            ToolTipText = "以管理员身份运行的窗口（如 HiBit）需要同级权限才能收起 / 展开"
        };
        _restartElevated.Click += (_, _) => RestartElevatedRequested?.Invoke();
        _menu.Items.Add(_restartElevated);

        _menu.Items.Add(new Forms.ToolStripSeparator());

        // 在线更新：从 app-releases 拉取清单，检查 / 下载 / 应用在同一入口完成。
        _update = new Forms.ToolStripMenuItem("检查更新")
        {
            ToolTipText = "从 app-releases 检查新版本，下载校验后重启替换"
        };
        _update.Click += (_, _) => CheckUpdateRequested?.Invoke();
        _menu.Items.Add(_update);

        // 版本信息放在退出上面：右键托盘即可确认当前跑的是哪次构建。
        _version = new Forms.ToolStripMenuItem("版本") { Enabled = false };
        _menu.Items.Add(_version);

        var exit = new Forms.ToolStripMenuItem("退出");
        exit.Click += (_, _) => ExitRequested?.Invoke();
        _menu.Items.Add(exit);

        // 托盘图标按系统小图标尺寸（16 / 20 / 24，随 DPI 变）取帧，避免 32 缩到 16 发糊。
        int iconSize = Forms.SystemInformation.SmallIconSize.Width;
        using (Bitmap normal = AppIcon.CreateBitmap(iconSize, singleWindowMode: false))
            _normalIcon = CreateIcon(normal);
        using (Bitmap single = AppIcon.CreateBitmap(iconSize, singleWindowMode: true))
            _singleWindowIcon = CreateIcon(single);

        _icon = new Forms.NotifyIcon
        {
            Icon = _normalIcon,
            Text = "任务栏收纳 · 单击切换单窗口模式 · 双击打开面板",
            Visible = true,
            ContextMenuStrip = _menu
        };
        // 单击要等系统双击时间过去才能确认「不是双击」，所以挂起一小会儿再执行。
        _clickTimer = new Forms.Timer { Interval = Forms.SystemInformation.DoubleClickTime };
        _clickTimer.Tick += (_, _) =>
        {
            _clickTimer.Stop();
            if (!_singleClickPending) return;
            _singleClickPending = false;
            ToggleSingleWindowRequested?.Invoke();
        };

        _icon.MouseClick += (_, e) =>
        {
            if (e.Button != Forms.MouseButtons.Left) return;
            // 单击：切换单窗口模式。先挂起，等过了双击时间没有第二击才执行。
            _singleClickPending = true;
            _clickTimer.Stop();
            _clickTimer.Start();
        };

        // 双击走的是 MouseDoubleClick：真双击时 MouseClick 只发第一下、
        // 第二下被换成 MouseDoubleClick，所以在这里撤掉挂起的单击并打开面板。
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button != Forms.MouseButtons.Left) return;
            _clickTimer.Stop();
            _singleClickPending = false;
            OpenPanelRequested?.Invoke();
        };

        // Win11 默认把新图标收进 ^：Explorer 的条目可能延迟出现，重试几次把它固定住。
        _promotionTimer = new Forms.Timer { Interval = 700 };
        _promotionTimer.Tick += (_, _) => TryPromoteIcon();
        _promotionTimer.Start();

        // 菜单关掉之后再把开着期间攒下的改动补上：从可见的下拉里删子项会把菜单收起来。
        _menu.Closed += (_, _) =>
        {
            if (!_sceneDirty) return;
            _sceneDirty = false;
            var pending = _pendingScenes;
            _sceneSignature = SignatureOf(pending);
            RebuildSceneItems(pending);
        };
    }

    public event Action OpenPanelRequested;

    /// <summary>托盘单击：切换单窗口模式（双击才是打开主面板）。</summary>
    public event Action ToggleSingleWindowRequested;
    public event Action StashRequested;
    public event Action ExpandLatestRequested;
    public event Action<int> SceneRequested;
    public event Action ExpandAllRequested;
    public event Action<bool> SingleWindowRequested;
    public event Action<bool> AutoStartRequested;
    public event Action ExitRequested;

    /// <summary>用户点了「以管理员身份重启」。</summary>
    public event Action RestartElevatedRequested;

    /// <summary>用户点了托盘的「检查更新」。</summary>
    public event Action CheckUpdateRequested;

    /// <summary>已经是管理员时隐藏「以管理员身份重启」：同权限下再提权没有意义。</summary>
    public void SetElevated(bool elevated)
    {
        if (_disposed) return;
        _restartElevated.Visible = !elevated;
    }

    /// <summary>在托盘菜单里显示「版本 1.0.0 · 构建时间」。</summary>
    public void SetVersion(string text)
    {
        if (_disposed) return;
        _version.Text = $"版本 {text}";
    }

    /// <summary>
    /// 把托盘图标固定到通知区：Explorer 延迟创建条目，最多重试 10 次（约 7 秒）；
    /// 失败只记一行日志，不影响托盘本身。
    /// </summary>
    private void TryPromoteIcon()
    {
        if (_disposed)
        {
            _promotionTimer.Stop();
            return;
        }

        var result = TrayIconPromotion.TryPromote(Environment.ProcessPath, out string message);
        if (result is TrayPromotionResult.Promoted or TrayPromotionResult.AlreadyPromoted)
        {
            _promotionTimer.Stop();
            if (result == TrayPromotionResult.Promoted) Diagnostics.Info("tray", message);
            return;
        }

        if (result == TrayPromotionResult.Pending && ++_promotionAttempts < 10) return;

        _promotionTimer.Stop();
        Diagnostics.Info("tray", $"托盘图标未能固定：{message}");
    }

    /// <summary>菜单项右侧显示当前快捷键，随用户改键实时更新。</summary>
    public void SetHotkeys(string stashGesture)
    {
        if (_disposed) return;
        _stashItem.ShortcutKeyDisplayString = stashGesture;
    }

    /// <summary>每次收纳 / 展开后刷新菜单：场景列表与可用状态。</summary>
    public void SetScenes(IReadOnlyList<StashGroupSummary> groups)
    {
        if (_disposed) return;

        string signature = SignatureOf(groups);
        if (signature == _sceneSignature) return;

        bool has = groups.Count > 0;

        _expandLatest.Enabled = has;
        _expandAll.Enabled = has;
        _sceneMenu.Enabled = has;

        // 菜单正开着时绝不动 DropDownItems：从可见的下拉里移除子项会把菜单在鼠标底下收起来
        // （剪枝只要让计数变一次就会触发，「按场景切换」会自己消失）。
        // 只记脏，等菜单 Closed 再重建。
        _pendingScenes = groups;
        if (_menu.Visible)
        {
            _sceneDirty = true;
            return;
        }

        RebuildSceneItems(groups);
        _sceneSignature = signature;
    }

    /// <summary>重建「按场景切换」子菜单；只在菜单没打开时调用。</summary>
    private void RebuildSceneItems(IReadOnlyList<StashGroupSummary> groups)
    {
        // 逐项移除并释放：定时 Prune 会反复刷新。
        foreach (Forms.ToolStripItem item in _sceneMenu.DropDownItems.Cast<Forms.ToolStripItem>().ToArray())
        {
            _sceneMenu.DropDownItems.Remove(item);
            item.Dispose();
        }

        foreach (var group in groups)
        {
            // 和胶囊、主面板同一套标识：用场景自己选的颜色 / 数字。
            string prefix = SceneBadge.PrefixOf(group.Badge);
            string head = string.IsNullOrEmpty(group.Name)
                ? $"{prefix}场景 {group.Id}"
                : $"{prefix}{group.Name}";
            var item = new Forms.ToolStripMenuItem($"{head} · {group.Count} 个窗口 · {group.State}");
            int id = group.Id;
            item.Click += (_, _) => SceneRequested?.Invoke(id);
            _sceneMenu.DropDownItems.Add(item);
        }
    }

    /// <summary>场景菜单的稳定签名：名字 / 数量 / 展开态 / 标识没变就不重建。</summary>
    private static string SignatureOf(IReadOnlyList<StashGroupSummary> groups)
        => StateSignature.Join(new[] { groups.Count.ToString() }) + "#" +
           StateSignature.Concat(groups.Select(group => StateSignature.Join(new[]
           {
               group.Id.ToString(), group.Count.ToString(), group.Expanded.ToString(),
               group.SavedId.ToString(), group.Name,
               group.Badge?.Color, group.Badge?.Number.ToString(), group.Badge?.Right.ToString()
           })));

    /// <summary>同步单窗口模式：勾选状态 + 托盘图标（普通 / 带「1」角标）。</summary>
    public void SetSingleWindowChecked(bool value)
    {
        if (_disposed) return;
        _singleWindow.Checked = value;
        _icon.Icon = value ? _singleWindowIcon : _normalIcon;
    }

    public void SetAutoStartChecked(bool value)
    {
        if (_disposed) return;
        _autoStart.Checked = value;
    }

    public void SetStatus(string text)
    {
        if (_disposed) return;
        string full = "任务栏收纳" + (string.IsNullOrEmpty(text) ? "" : " · " + text);
        _icon.Text = full.Length > 63 ? full[..63] : full;
    }

    /// <summary>更新进展写进菜单项文字，右键即可看到当前状态。</summary>
    public void SetUpdateStatus(string text)
    {
        if (_disposed) return;
        _update.Text = string.IsNullOrWhiteSpace(text) ? "检查更新" : "检查更新 · " + text;
        SetStatus(text);
    }

    public void ShowBalloon(string text)
    {
        if (_disposed) return;
        _icon.ShowBalloonTip(2500, "任务栏收纳", text, Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _clickTimer.Stop();
        _clickTimer.Dispose();
        _promotionTimer.Stop();
        _promotionTimer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _normalIcon.Dispose();
        _singleWindowIcon.Dispose();
        foreach (IntPtr handle in _iconHandles)
            NativeMethods.DestroyIcon(handle);
        _iconHandles.Clear();
    }

    /// <summary>位图转成托盘用的 Icon；HICON 句柄由本类统一销毁。</summary>
    private Icon CreateIcon(Bitmap bitmap)
    {
        IntPtr handle = bitmap.GetHicon();
        _iconHandles.Add(handle);
        return Icon.FromHandle(handle);
    }
}

/// <summary>
/// 占两行高度的菜单项：用于「单窗口模式」这种模式开关，点起来更醒目。
/// 原生排版会把标题压在上半格，垂直居中由 <see cref="DarkMenuRenderer"/> 统一处理。
/// </summary>
internal sealed class TallMenuItem : Forms.ToolStripMenuItem
{
    public TallMenuItem(string text) : base(text)
    {
    }

    public override Size GetPreferredSize(Size constrainingSize)
    {
        Size size = base.GetPreferredSize(constrainingSize);
        return new Size(size.Width, size.Height * 2);
    }
}
