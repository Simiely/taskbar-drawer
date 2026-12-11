using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace TaskbarDrawer.UI;

/// <summary>
/// 轻量重命名输入框：普通 WPF 对话框，回车确定 / Esc 取消。
/// 主面板与胶囊右键菜单共用，避免为了改一个名字再开一套设置页。
/// </summary>
public sealed class TextPromptWindow : ToolWindowBase
{
    private readonly TextBox _input;

    private TextPromptWindow(string title, string hint, string initial)
    {
        WindowStyle = WindowStyle.SingleBorderWindow;
        Background = Theme.PanelBackground;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 340;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _input = new TextBox
        {
            Text = initial ?? "",
            FontFamily = Ui.Font,
            FontSize = 12.5,
            Foreground = Theme.TextPrimary,
            Background = Theme.ControlBackground,
            BorderBrush = Theme.PanelBorder,
            BorderThickness = new Thickness(1),
            CaretBrush = Brushes.White,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 10, 0, 0),
            SelectionBrush = Theme.AccentBrush
        };
        _input.SelectAll();

        var stack = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        stack.Children.Add(Ui.Text(title, 13, FontWeights.SemiBold, Theme.TextPrimary, wrap: true));
        stack.Children.Add(Ui.Text(hint, 10.5, FontWeights.Normal, Theme.TextMuted, wrap: true));
        stack.Children.Add(_input);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var cancel = Ui.Id(Ui.ActionButton("取消", () => { DialogResult = false; }), "prompt.cancel");
        cancel.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(cancel);
        buttons.Children.Add(Ui.Id(Ui.ActionButton("确定", () =>
        {
            if (string.IsNullOrWhiteSpace(_input.Text)) return;
            DialogResult = true;
        }, accent: true), "prompt.ok"));
        stack.Children.Add(buttons);

        // 原生窗口已经提供边框，内容区不再重复圆角外框。
        Content = new Border { Background = Theme.PanelBackground, Child = stack };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (!string.IsNullOrWhiteSpace(_input.Text)) DialogResult = true;
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                DialogResult = false;
            }
        };

        Loaded += (_, _) => _input.Focus();
    }

    /// <summary>
    /// 弹出输入框；取消 / 空名字返回 null。
    /// owner 可见时挂上去，让输入框停在编辑器 / 面板正中央，而不是屏幕中央。
    /// </summary>
    public static string Ask(string title, string hint, string initial, Window owner = null)
    {
        var window = new TextPromptWindow(title, hint, initial);
        if (owner != null && owner.IsVisible)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        return window.ShowDialog() == true ? window._input.Text.Trim() : null;
    }

}
