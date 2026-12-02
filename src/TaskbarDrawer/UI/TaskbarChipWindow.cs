using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using TaskbarDrawer.Core;
using TaskbarDrawer.Interop;

namespace TaskbarDrawer.UI;

/// <summary>监控条的一段文字：Alert=true 时用告警色（红色）。</summary>
public sealed record ChipTextSegment(string Text, bool Alert);

/// <summary>
/// 一枚任务栏胶囊：贴住任务栏的 topmost 无边框小窗，显示「场景标识 + 场景名」。
/// 视觉跟任务栏按钮一致：静止时完全透明，鼠标悬停叠一层半透明灰；
/// 已展开的场景常驻一层更淡的灰，一眼能看出哪个场景正在屏幕上。
/// Win11 不支持 DeskBand，所以它是独立窗口——样式必须带 TOOLWINDOW（不进 Alt+Tab）+
/// NOACTIVATE（点击不抢前台），但<b>不能</b>带 TRANSPARENT（那是鼠标穿透，会点不到）。
/// </summary>
public sealed class TaskbarChipWindow : Window
{
    /// <summary>胶囊文字字号（DIP）；宽度估算与渲染共用，避免两处漂移。</summary>
    internal const double TextFontSize = 11.5;

    private static readonly SolidColorBrush NormalBackground = Brushes.Transparent;
    private static readonly SolidColorBrush NormalHover = Theme.Frozen(0x2E, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush ExpandedBackground = Theme.Frozen(0x1A, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush ExpandedHover = Theme.Frozen(0x3D, 0xFF, 0xFF, 0xFF);

    private readonly Border _root;
    private readonly ContentControl _badge;
    private readonly TextBlock _text;
    private readonly StackPanel _rows;
    private readonly ToolTip _tooltip;
    private IntPtr _hwnd;
    private bool _expanded;
    private bool _hovering;
    private bool _vertical;
    private string _fullText = "";
    private string _shortText;
    private IReadOnlyList<ChipTextSegment> _segments;
    private SceneBadge _badgeValue;
    private double _badgeSize = 14;

    /// <summary>
    /// true = 场景胶囊（可点）；false = 只读统计条（鼠标穿透，不挡任务栏点击）。
    /// 必须在 <see cref="EnsureReady"/> 之前设置。
    /// </summary>
    public bool Interactive { get; init; } = true;

    public TaskbarChipWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Manual;
        Width = 54;
        Height = 26;

        _badge = new ContentControl
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0),
            Visibility = Visibility.Collapsed,
            IsTabStop = false,
            Focusable = false
        };

        _text = new TextBlock
        {
            Text = "",
            Foreground = Theme.TextPrimary,
            FontFamily = Ui.Font,
            FontSize = TextFontSize,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            // 竖排任务栏只有 ~100 px 宽：场景名太长时省略，而不是被窗口边缘硬切掉。
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        // 竖排监控条的「左标签 + 右数值」两列行容器；只在只读统计条上使用。
        _rows = new StackPanel
        {
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var panel = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Grid.SetColumn(_badge, 0);
        Grid.SetColumn(_text, 1);
        panel.Children.Add(_badge);
        panel.Children.Add(_text);

        _root = new Border
        {
            CornerRadius = new CornerRadius(13),
            Background = NormalBackground,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 0, 8, 0),
            Child = panel,
            Cursor = Interactive ? Cursors.Hand : Cursors.Arrow
        };
        _root.MouseEnter += (_, _) =>
        {
            _hovering = true;
            ApplyVisual();
        };
        _root.MouseLeave += (_, _) =>
        {
            _hovering = false;
            ApplyVisual();
        };
        _root.MouseLeftButtonUp += (_, _) => Clicked?.Invoke(this, EventArgs.Empty);
        _root.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            RightClicked?.Invoke(this, EventArgs.Empty);
        };
        Content = _root;

        _tooltip = new ToolTip
        {
            Background = Theme.Frozen(0xF7, 0x1C, 0x1C, 0x1E),
            Foreground = Theme.Frozen(0xF5, 0xFF, 0xFF, 0xFF),
            BorderBrush = Theme.Frozen(0x33, 0xFF, 0xFF, 0xFF),
            FontFamily = Ui.Font,
            FontSize = 12,
            Padding = new Thickness(11, 8, 11, 8),
            Placement = PlacementMode.Top,
            PlacementTarget = _root
        };
        _root.ToolTip = _tooltip;
    }

    public event EventHandler Clicked;
    public event EventHandler RightClicked;

    public IntPtr Handle => _hwnd;

    /// <summary>当前是否真的显示在屏幕上（被任务栏盖住仍算显示）。</summary>
    public bool Shown => IsVisible;

    /// <summary>
    /// 调整悬浮提示的弹出方向：横排任务栏弹在上方，竖排任务栏弹到屏幕内侧，
    /// 避免提示框正好盖住相邻那枚胶囊（盖住时用户会以为胶囊消失）。
    /// </summary>
    public void SetTooltipPlacement(PlacementMode mode)
    {
        if (_tooltip.Placement == mode) return;
        _tooltip.Placement = mode;
    }

    /// <summary>创建句柄（不显示），并挂上「点击不抢前台」所需的 WndProc。</summary>
    public void EnsureReady()
    {
        if (_hwnd != IntPtr.Zero) return;
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.ApplyChipStyles(_hwnd);
        if (!Interactive) NativeMethods.ApplyClickThrough(_hwnd);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
    }

    /// <summary>设置场景标识、显示文字、悬浮提示与展开态配色。</summary>
    /// <param name="segments">可选的分段文字：用于监控条按项着色；为空时直接显示 text。</param>
    public void SetContent(SceneBadge badge, string text, string tooltip, bool expanded,
        IReadOnlyList<ChipTextSegment> segments = null)
    {
        _badgeValue = badge;
        _fullText = text ?? "";
        _segments = segments;
        _tooltip.Content = tooltip;
        _tooltip.IsEnabled = !string.IsNullOrEmpty(tooltip);
        ApplyLayout();
        if (_expanded != expanded)
        {
            _expanded = expanded;
            ApplyVisual();
        }
    }

    /// <summary>
    /// 竖排任务栏固定「标识在上、名字在下」两行。
    /// <paramref name="shortText"/> 是竖排用的短名字（最多 3 字），完整名字在 tooltip 里。
    /// </summary>
    public void SetLayout(bool vertical, string shortText = null)
    {
        if (_vertical == vertical && _shortText == shortText) return;
        _vertical = vertical;
        _shortText = shortText;
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        _badgeSize = _vertical ? 17 : 14;
        _badge.Content = _badgeValue == null ? null : Ui.Badge(_badgeValue, _badgeSize);
        _badge.Visibility = _badgeValue == null ? Visibility.Collapsed : Visibility.Visible;

        if (_vertical)
        {
            _root.Padding = new Thickness(3, 2, 3, 2);
            _text.FontSize = 10;
            _badge.Margin = new Thickness(0, 0, 0, 1);
            _badge.HorizontalAlignment = HorizontalAlignment.Center;

            // 只读统计条：竖排用「左标签 + 右数值」两列，标签贴左、数值贴右，中间自然留白。
            bool twoColumns = !Interactive && _segments is { Count: > 0 };
            if (twoColumns) ApplyVerticalRows();
            else ApplyText(_shortText ?? _fullText);

            if (_root.Child is not StackPanel)
            {
                DetachChildren();
                var stack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                stack.Children.Add(_badge);
                stack.Children.Add(_text);
                stack.Children.Add(_rows);
                _root.Child = stack;
            }

            var stackPanel = (StackPanel)_root.Child;
            stackPanel.HorizontalAlignment = twoColumns ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
            _rows.Visibility = twoColumns ? Visibility.Visible : Visibility.Collapsed;
            _text.Visibility = twoColumns ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            _root.Padding = new Thickness(8, 0, 8, 0);
            _text.FontSize = TextFontSize;
            ApplyText(_fullText);
            _rows.Visibility = Visibility.Collapsed;
            _text.Visibility = Visibility.Visible;
            _badge.Margin = new Thickness(0, 0, 5, 0);
            _badge.HorizontalAlignment = HorizontalAlignment.Center;

            if (_root.Child is not Grid)
            {
                DetachChildren();
                var panel = new Grid
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Center
                };
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(_badge, 0);
                Grid.SetColumn(_text, 1);
                panel.Children.Add(_badge);
                panel.Children.Add(_text);
                _root.Child = panel;
            }
        }
    }

    /// <summary>
    /// 渲染文字：有分段时逐段着色（告警段用红色），分段内的换行转成 LineBreak；
    /// 没有分段时退回整段文本。
    /// </summary>
    private void ApplyText(string fallback)
    {
        _text.Inlines.Clear();
        if (_segments == null || _segments.Count == 0)
        {
            _text.Text = fallback;
            return;
        }

        foreach (var segment in _segments)
        {
            string[] lines = segment.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) _text.Inlines.Add(new LineBreak());
                if (lines[i].Length == 0) continue;
                _text.Inlines.Add(new Run(lines[i])
                {
                    Foreground = segment.Alert ? Theme.DangerBrush : Theme.TextPrimary
                });
            }
        }
    }

    /// <summary>
    /// 竖排监控条逐行渲染：每行拆成「左标签 + 右数值」（CPU / 15%、内存 / 49%、↑ / 26.3K），
    /// 标签贴左、数值贴右，中间自然留白；告警项整行用红色。
    /// </summary>
    private void ApplyVerticalRows()
    {
        _rows.Children.Clear();
        if (_segments == null) return;

        foreach (var segment in _segments)
        {
            foreach (string line in segment.Text.Split('\n'))
            {
                if (line.Length == 0) continue;
                _rows.Children.Add(CreateRow(line, segment.Alert));
            }
        }
    }

    private static Grid CreateRow(string line, bool alert)
    {
        var row = new Grid
        {
            Height = 14,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        int split = line.IndexOf(' ');
        string label = split > 0 ? line[..split] : line;
        string value = split > 0 ? line[(split + 1)..].TrimStart() : "";

        var brush = alert ? Theme.DangerBrush : Theme.TextPrimary;
        var left = new TextBlock
        {
            Text = label,
            FontFamily = Ui.Font,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = brush,
            VerticalAlignment = VerticalAlignment.Center
        };
        var right = new TextBlock
        {
            Text = value,
            FontFamily = Ui.Font,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = brush,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right
        };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        return row;
    }

    private void DetachChildren()
    {
        if (_badge.Parent is Panel badgeParent) badgeParent.Children.Remove(_badge);
        if (_text.Parent is Panel textParent) textParent.Children.Remove(_text);
        if (_rows.Parent is Panel rowsParent) rowsParent.Children.Remove(_rows);
    }

    /// <summary>按物理像素摆放；首次显示时先设好 DIP 位置再 Show，避免在屏幕左上角闪一下。</summary>
    public void ShowAt(int xPx, int yPx, int widthPx, int heightPx)
    {
        if (_hwnd == IntPtr.Zero) return;

        double scale = NativeMethods.DpiOf(_hwnd) / 96.0;
        if (Math.Abs(Width - widthPx / scale) > 0.5) Width = widthPx / scale;
        if (Math.Abs(Height - heightPx / scale) > 0.5) Height = heightPx / scale;
        _root.CornerRadius = new CornerRadius(heightPx / scale / 2);

        if (!IsVisible)
        {
            Left = xPx / scale;
            Top = yPx / scale;
            Show();
        }

        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, xPx, yPx, widthPx, heightPx,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    public void HideChip()
    {
        if (IsVisible) Hide();
    }

    /// <summary>
    /// 只把窗口抬回 topmost 波段的最上面，不动位置和尺寸。
    /// 任务栏和胶囊同属一个波段，谁最后被抬起谁在上面；被任务栏压住后
    /// 走完整重排（SetWindowPos 带位置尺寸 + WPF 重新布局）代价太大，
    /// 这条最小复位动作只改 z 序，每次被盖都能立刻用。
    /// </summary>
    public void Raise()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    private void ApplyVisual()
    {
        if (_expanded)
            _root.Background = _hovering ? ExpandedHover : ExpandedBackground;
        else
            _root.Background = _hovering ? NormalHover : NormalBackground;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }
        return IntPtr.Zero;
    }
}
