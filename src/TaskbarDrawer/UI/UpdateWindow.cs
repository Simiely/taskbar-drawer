#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TaskbarDrawer.Core.Updater;

namespace TaskbarDrawer.UI;

/// <summary>
/// 在线更新进度窗：检查 → 下载（带百分比 / 速度）→ 校验 → 安装重启，一个窗口走完。
///
/// 为什么必须是独立窗口而不是面板里一行字：下载完成后会自动替换 exe 并重启进程，
/// 用户需要知道「现在发生什么、还要多久、能不能取消」。面板可能被收起、可能在另一块屏，
/// 一条状态文字撑不住这三件事。
///
/// 下载完成即自动应用，所以这个窗口同时承担「防重复触发」的职责：
/// 同一次会话里只允许存在一个实例（见 AppShell 的 _updateWindow）。
/// </summary>
public sealed class UpdateWindow : ToolWindowBase
{
    private readonly TextBlock _status;
    private readonly TextBlock _detail;
    private readonly ProgressBar _bar;
    private readonly Button _close;
    private readonly TextBlock _closeLabel;

    private long _lastBytes;
    private int _lastTick;
    private bool _finished;

    /// <summary>用户点了「取消」。下载中才能取消，安装阶段按钮已禁用。</summary>
    public event Action? CancelRequested;

    /// <param name="owner">
    /// 主面板。有 owner 时按面板居中——用户刚点的就是它，弹窗必须出现在同一个位置附近，
    /// 否则按光标屏居中会压在被 Topmost 面板下面，看起来像"没反应"。
    /// </param>
    public UpdateWindow(Window? owner = null, double width = 420)
    {
        Title = "在线更新";
        Width = width;
        // 高度跟内容走：失败时错误信息可能换行成两三行，固定高度会把按钮挤出去。
        SizeToContent = SizeToContent.Height;
        MinHeight = 172;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _status = Ui.Text("检查更新…", 13, FontWeights.SemiBold, Theme.TextPrimary, wrap: true);
        _status.Margin = new Thickness(0, 0, 0, 12);

        _bar = new ProgressBar
        {
            Height = 6,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            IsIndeterminate = true,
            Foreground = Theme.AccentBrush,
            Background = Theme.ControlBackground,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };

        _detail = Ui.Text("正在读取发布清单…", 11, FontWeights.Normal, Theme.TextMuted);
        _detail.Margin = new Thickness(0, 10, 0, 0);

        _close = Ui.ActionButton("取消", OnCloseClicked, accent: false, enabled: true, out _closeLabel);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };
        footer.Children.Add(_close);

        var root = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        root.Children.Add(_status);
        root.Children.Add(_bar);
        root.Children.Add(_detail);
        root.Children.Add(Ui.Divider());
        root.Children.Add(footer);
        Content = root;

        // 有面板就贴着面板居中；没有面板（从托盘唤起）才退回「光标所在屏居中」。
        if (owner != null)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            Topmost = true;
        }

        Loaded += (_, _) =>
        {
            if (Owner == null) CenterOnCursorScreen();
            // 只设 Topmost 不会抢焦点：被面板 / 别的置顶窗压住时用户以为没弹。
            Activate();
        };
        _lastTick = Environment.TickCount;
    }

    private void CenterOnCursorScreen()
    {
        if (!ScreenPlacement.TryWorkAreaOfCursor(out Rect work)) return;
        Left = work.Left + (work.Width - ActualWidth) / 2;
        Top = work.Top + (work.Height - ActualHeight) / 2;
    }

    /// <summary>状态文案（用户看的主句）。</summary>
    public void SetStatus(string text)
    {
        _status.Text = text;
        if (_bar.IsIndeterminate) _detail.Text = text;
    }

    /// <summary>不确定进度（检查清单 / 校验 / 安装）：条子来回跑，不假装知道百分比。</summary>
    public void SetIndeterminate(string detail)
    {
        _bar.IsIndeterminate = true;
        _detail.Text = detail;
    }

    /// <summary>下载进度：条子按字节推进，右下角带瞬时速度。</summary>
    public void SetTransfer(DownloadProgress transfer)
    {
        if (_finished) return;

        _bar.IsIndeterminate = transfer.Total <= 0;
        if (transfer.Total > 0)
        {
            double percent = Math.Clamp(transfer.Received * 100.0 / transfer.Total, 0, 100);
            _bar.Value = percent;
        }

        _detail.Text = transfer.Total > 0
            ? $"{Describe(transfer.Received)} / {Describe(transfer.Total)} · {Speed(transfer.Received)}"
            : $"已下载 {Describe(transfer.Received)}";
    }

    /// <summary>进入安装阶段：进度已满，按钮失去意义（进程马上要退出）。</summary>
    public void SetInstalling(string text)
    {
        _bar.IsIndeterminate = false;
        _bar.Value = 100;
        SetStatus(text);
        SetButton("请稍候…", enabled: false);
    }

    /// <summary>结束：显示结果，按钮变成「关闭」。</summary>
    public void Finish(string text)
    {
        _finished = true;
        // 进度条与细节行都是过程产物：结束后留着会显示满格进度和「正在检查更新…」这种过期文案。
        _bar.Visibility = Visibility.Collapsed;
        _detail.Visibility = Visibility.Collapsed;
        SetStatus(text);
        SetButton("关闭", enabled: true);
    }

    private void SetButton(string text, bool enabled)
    {
        _closeLabel.Text = text;
        _close.IsEnabled = enabled;
        _close.Opacity = enabled ? 1 : 0.45;
    }

    private void OnCloseClicked()
    {
        if (_finished)
        {
            Close();
            return;
        }

        // 下载中点「取消」：先告诉调用方停下载，按钮自己失效，避免连点。
        SetButton("正在取消…", enabled: false);
        CancelRequested?.Invoke();
    }

    private string Speed(long received)
    {
        int now = Environment.TickCount;
        int elapsed = now - _lastTick;
        string speed = "";
        if (elapsed >= 250)
        {
            long delta = received - _lastBytes;
            if (delta > 0 && elapsed > 0)
                speed = $"{Describe(delta * 1000 / elapsed)}/s";
            _lastBytes = received;
            _lastTick = now;
        }
        return speed;
    }

    /// <summary>字节数按 1024 进制取一位小数；进度文字里不出现 B 以下的单位。</summary>
    internal static string Describe(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:0} KB";
        double mb = kb / 1024.0;
        return mb < 10 ? $"{mb:0.0} MB" : $"{mb:0} MB";
    }
}
