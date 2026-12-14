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
/// 设置控件：徽标缩放滑块、热键行。
/// </summary>
public sealed partial class MainPanelWindow : ToolWindowBase
{

    /// <summary>紧凑的「标识大小」滑块：放在刷新间隔右侧，不再单独占一块外观区。</summary>
    private FrameworkElement BuildBadgeScaleField()
    {
        var stack = new StackPanel();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = Text("标识大小", 10.5, FontWeights.Normal, Theme.TextPrimary);
        name.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(name);
        _badgeValue = Text($"{SceneIconMetrics.DefaultBadgeScale * 100:0}%", 10.5,
            FontWeights.SemiBold, Theme.TextPrimary);
        _badgeValue.HorizontalAlignment = HorizontalAlignment.Right;
        _badgeValue.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_badgeValue, 1);
        head.Children.Add(_badgeValue);
        stack.Children.Add(head);

        _badgeSlider = new Slider
        {
            Minimum = SceneIconMetrics.MinBadgeScale * 100,
            Maximum = SceneIconMetrics.MaxBadgeScale * 100,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            Margin = new Thickness(0, 1, 0, 0),
            Value = SceneIconMetrics.DefaultBadgeScale * 100
        };
        _badgeSlider.ValueChanged += (_, e) =>
        {
            _badgeValue.Text = $"{e.NewValue:0}%";
            CommandRequested?.Invoke(new SetSceneBadgeScaleCommand(e.NewValue / 100.0));
        };
        Ui.Id(_badgeSlider, "panel.badgeScale");
        stack.Children.Add(_badgeSlider);

        return new Border
        {
            Background = Theme.PanelCard,
            BorderBrush = Theme.PanelBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            Child = stack,
            ToolTip = "场景标识（圆点 / 数字）的大小；合并任务栏下显示在按钮右下角"
        };
    }

    private FrameworkElement BuildHotkeys(Button stashEdit)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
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
}
