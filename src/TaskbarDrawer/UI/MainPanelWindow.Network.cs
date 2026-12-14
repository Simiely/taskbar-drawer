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
/// 网卡菜单与实时网速：只服务面板里的下拉菜单。
/// </summary>
public sealed partial class MainPanelWindow : ToolWindowBase
{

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
        var defaultRoute = NetworkInterfacePresentation.DefaultRoute(choices);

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
            string name = NetworkInterfacePresentation.MenuName(choice);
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
        var defaultRoute = NetworkInterfacePresentation.DefaultRoute(choices);

        if (_autoNetworkSpeed != null)
            _autoNetworkSpeed.Text = NetworkInterfacePresentation.AutomaticSpeedText(defaultRoute);

        foreach (var choice in choices)
        {
            if (!_networkInterfaceSpeedLabels.TryGetValue(choice.Id, out var label)) continue;
            label.Text = NetworkInterfacePresentation.SpeedText(
                choice.IsUp, choice.UpBytesPerSecond, choice.DownBytesPerSecond);
        }
    }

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

        speedLabel = Text(NetworkInterfacePresentation.SpeedText(online, up, down),
            11, FontWeights.Normal, Theme.TextMuted);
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
            CommandRequested?.Invoke(new SetNetworkInterfaceCommand(id));
            _networkInterfacePopup.IsOpen = false;
        }, null, new Thickness(8, 7, 8, 7), $"网卡 {name}");
        button.Margin = new Thickness(0, 1, 0, 1);
        return Ui.Id(button, $"panel.networkInterface.{automationSuffix}");
    }

    private void UpdateNetworkInterfaceSummary()
    {
        var statuses = new List<NetworkInterfaceStatus>(_networkInterfaces.Count);
        foreach (var item in _networkInterfaces)
        {
            statuses.Add(new NetworkInterfaceStatus(item.Id, item.Name, item.IsUp));
        }
        _networkInterfaceRow.SetSummary(
            NetworkInterfacePresentation.Summary(statuses, _networkInterfaceId));
    }
}
