using TaskbarDrawer.UI;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 网卡菜单 / 摘要的文案规则：默认路由标记、未连接后缀、选中项失效后的回退。
/// 面板只负责摆放，这些判断不再散落在 UI 方法里。
/// </summary>
public class NetworkInterfacePresentationTests
{
    private static NetworkInterfaceChoice Choice(
        string id, string name, bool up = true, bool isDefault = false)
        => new(id, name, up, isDefault, 0, 0);

    [Fact]
    public void 默认路由取第一个标记项()
    {
        var choices = new[]
        {
            Choice("a", "网卡A"),
            Choice("b", "网卡B", isDefault: true),
            Choice("c", "网卡C", isDefault: true)
        };
        Assert.Equal("b", NetworkInterfacePresentation.DefaultRoute(choices)?.Id);
    }

    [Fact]
    public void 没有默认路由时返回空()
        => Assert.Null(NetworkInterfacePresentation.DefaultRoute(new[] { Choice("a", "网卡A") }));

    [Fact]
    public void 菜单行按默认与连接状态加后缀()
    {
        Assert.Equal("网卡A · 默认", NetworkInterfacePresentation.MenuName(Choice("a", "网卡A", isDefault: true)));
        Assert.Equal("网卡B（未连接）", NetworkInterfacePresentation.MenuName(Choice("b", "网卡B", up: false)));
        Assert.Equal("网卡C · 默认（未连接）",
            NetworkInterfacePresentation.MenuName(Choice("c", "网卡C", up: false, isDefault: true)));
    }

    [Fact]
    public void 离线网速显示破折号()
    {
        Assert.Equal("—", NetworkInterfacePresentation.SpeedText(false, 100, 200));
        Assert.StartsWith("↑ ", NetworkInterfacePresentation.SpeedText(true, 2048, 4096));
    }

    [Fact]
    public void 自动项跟随默认路由_没有默认路由按在线显示零()
    {
        Assert.Equal("↑ 0.00B  ↓ 0.00B", NetworkInterfacePresentation.AutomaticSpeedText(null));
        Assert.Equal("—", NetworkInterfacePresentation.AutomaticSpeedText(Choice("a", "网卡A", up: false)));
    }

    [Theory]
    [InlineData("", "自动")]
    [InlineData("a", "网卡A")]
    public void 选中项正常时显示名称(string selectedId, string expected)
    {
        var items = new[] { new NetworkInterfaceStatus("a", "网卡A", true) };
        Assert.Equal(expected, NetworkInterfacePresentation.Summary(items, selectedId));
    }

    [Fact]
    public void 选中项掉线时标注未连接()
    {
        var items = new[] { new NetworkInterfaceStatus("a", "网卡A", false) };
        Assert.Equal("网卡A（未连接）", NetworkInterfacePresentation.Summary(items, "a"));
    }

    [Fact]
    public void 选中项消失时回退自动()
    {
        var items = new[] { new NetworkInterfaceStatus("b", "网卡B", true) };
        Assert.Equal("已移除 · 自动", NetworkInterfacePresentation.Summary(items, "a"));
    }
}
