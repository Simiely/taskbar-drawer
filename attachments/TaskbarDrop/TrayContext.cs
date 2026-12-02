using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal sealed class TrayContext : ApplicationContext
{
    private readonly AppPaths paths;
    private readonly Settings settings;
    private readonly Logger log;
    private readonly NotifyIcon tray;
    private readonly ToolStripMenuItem enabledItem;
    private readonly ToolStripMenuItem autoStartItem;
    private readonly ToolStripMenuItem loggingItem;
    private readonly Icon icon;

    private DropBridge? bridge;

    public TrayContext(AppPaths paths, Settings settings, Logger log, string version)
    {
        this.paths = paths;
        this.settings = settings;
        this.log = log;

        icon = AppIcon.Load();

        enabledItem = new ToolStripMenuItem("启用拖放", null, (_, _) => ToggleEnabled())
        {
            Checked = settings.Enabled
        };
        autoStartItem = new ToolStripMenuItem("开机自启", null, (_, _) => ToggleAutoStart())
        {
            Checked = settings.AutoStart
        };
        loggingItem = new ToolStripMenuItem("记录日志（含文件路径）", null, (_, _) => ToggleLogging())
        {
            Checked = settings.Logging
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem($"任务栏拖放 v{version}") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(enabledItem);
        menu.Items.Add(autoStartItem);
        menu.Items.Add(loggingItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("打开日志目录", null, (_, _) => OpenLogs()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => ExitThread()));

        tray = new NotifyIcon
        {
            Icon = icon,
            Text = "任务栏拖放：把文件拖到任务栏图标即可打开",
            Visible = true,
            ContextMenuStrip = menu
        };

        if (settings.Enabled) StartBridge();

        if (settings.FirstRun)
        {
            tray.ShowBalloonTip(5000, "任务栏拖放",
                "拖动文件到任务栏图标上松手，即可用对应应用打开。", ToolTipIcon.Info);
            settings.FirstRun = false;
            settings.Save();
        }
    }

    private void ToggleEnabled()
    {
        settings.Enabled = !settings.Enabled;
        enabledItem.Checked = settings.Enabled;
        settings.Save();

        if (settings.Enabled)
        {
            StartBridge();
        }
        else
        {
            StopBridge();
        }

        log.WriteLine($"用户切换：启用拖放={settings.Enabled}");
    }

    private void ToggleAutoStart()
    {
        settings.AutoStart = !settings.AutoStart;
        autoStartItem.Checked = settings.AutoStart;
        settings.Save();
        settings.SyncAutoStart(log);
        log.WriteLine($"用户切换：开机自启={settings.AutoStart}");
    }

    private void ToggleLogging()
    {
        settings.Logging = !settings.Logging;
        loggingItem.Checked = settings.Logging;

        if (settings.Logging) log.Enable();
        log.WriteLine($"用户切换：记录日志={settings.Logging}");
        log.Enabled = settings.Logging;
        settings.Save();
    }

    private void StartBridge()
    {
        if (bridge != null) return;
        bridge = new DropBridge(log);
        bridge.Start();
    }

    private void StopBridge()
    {
        bridge?.Dispose();
        bridge = null;
    }

    private void OpenLogs()
    {
        try
        {
            Directory.CreateDirectory(paths.LogDirectory);
            Process.Start(new ProcessStartInfo(paths.LogDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            log.WriteLine("打开日志目录失败: " + ex.Message);
        }
    }

    protected override void ExitThreadCore()
    {
        StopBridge();
        tray.Visible = false;
        tray.Dispose();
        icon.Dispose();
        log.WriteLine("已退出");
        base.ExitThreadCore();
    }
}
