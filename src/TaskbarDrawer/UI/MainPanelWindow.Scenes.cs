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
/// 场景列表：运行中/已关闭的卡片、徽标圆点。
/// </summary>
public sealed partial class MainPanelWindow : ToolWindowBase
{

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
            Ui.ActionButton("关闭窗口", () => CommandRequested?.Invoke(new CloseSceneWindowsCommand(id))),
            $"panel.scene.{id}.close");
        close.Margin = new Thickness(0, 0, 6, 0);
        close.VerticalAlignment = VerticalAlignment.Center;
        close.ToolTip = "关闭这个场景自己的窗口（等于逐个点 ×）；场景胶囊保留，之后还能打开";
        Grid.SetColumn(close, 1);
        grid.Children.Add(close);

        if (!string.IsNullOrEmpty(savedId))
        {
            var edit = Ui.Id(
                Ui.ActionButton("详情", () => CommandRequested?.Invoke(new OpenSceneEditorCommand(savedId)), accent: true),
                $"panel.scene.{id}.detail");
            edit.VerticalAlignment = VerticalAlignment.Center;
            edit.ToolTip = "在面板旁边打开场景详情：移除 / 追加窗口、换标识、重命名或删除；再次点击同一场景的详情可收起";
            Grid.SetColumn(edit, 2);
            grid.Children.Add(edit);
        }

        return SceneCard(grid, () => CommandRequested?.Invoke(new ToggleSceneCommand(id)),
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
            Ui.ActionButton("打开", () => CommandRequested?.Invoke(new RestoreSceneCommand(id)), accent: true),
            $"panel.saved.{id}.open");
        toggle.Margin = new Thickness(0, 0, 6, 0);
        toggle.VerticalAlignment = VerticalAlignment.Center;
        toggle.ToolTip = "启动这个场景的软件，并摆回保存时的窗口位置";
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        var edit = Ui.Id(
            Ui.ActionButton("详情", () => CommandRequested?.Invoke(new OpenSceneEditorCommand(id))),
            $"panel.saved.{id}.detail");
        edit.VerticalAlignment = VerticalAlignment.Center;
        edit.ToolTip = "在面板旁边打开场景详情：移除 / 追加窗口、换标识、重命名或删除；再次点击同一场景的详情可收起";
        Grid.SetColumn(edit, 2);
        grid.Children.Add(edit);

        return SceneCard(grid, () => CommandRequested?.Invoke(new RestoreSceneCommand(id)),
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
