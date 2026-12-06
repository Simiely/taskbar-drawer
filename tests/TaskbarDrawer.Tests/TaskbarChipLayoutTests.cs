using TaskbarDrawer.UI;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 胶囊尺寸规则：内容度量一律是 DIP，物理尺寸只在边界乘任务栏所在屏的缩放。
/// 这里把 42 / 64 锁在 DIP 语义上，并覆盖 96–192 DPI 的换算，防止再出现
/// 「100% 下全绿、高 DPI 必裁」的回归。
/// </summary>
public class TaskbarChipLayoutTests
{
    [Theory]
    [InlineData("↑ 1.2M", 22)]
    [InlineData("↑ 1.2M\n↓ 8.4M", 36)]
    [InlineData("↑ 1.2M\n↓ 8.4M\nCPU 23%", 50)]
    [InlineData("↑ 1.2M\n↓ 8.4M\nCPU 23%\n内存 61%", 64)]
    public void 竖排监控条高度按行数自适应_单位是DIP(string text, int expected)
        => Assert.Equal(expected, TaskbarChipLayer.VerticalStatsHeightDip(text));

    [Fact]
    public void 竖排胶囊固定两行高度42DIP()
        => Assert.Equal(42, TaskbarChipLayer.VerticalChipHeightDip);

    [Theory]
    [InlineData(96, 64, 64)]
    [InlineData(120, 64, 80)]
    [InlineData(144, 64, 96)]
    [InlineData(168, 64, 112)]
    [InlineData(192, 64, 128)]
    public void DIP按真实DPI向上取整换算成物理像素(int dpi, int dip, int expectedPx)
        => Assert.Equal(expectedPx, ChipMetrics.ToPixels(dip, dpi / 96.0));

    [Theory]
    [InlineData(96, 42, 42)]
    [InlineData(120, 42, 53)]
    [InlineData(144, 42, 63)]
    [InlineData(168, 42, 74)]
    [InlineData(192, 42, 84)]
    public void 竖排胶囊高度按DPI换算(int dpi, int dip, int expectedPx)
        => Assert.Equal(expectedPx, ChipMetrics.ToPixels(dip, dpi / 96.0));

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    public void 无效缩放按100percent处理(double scale)
        => Assert.Equal(1.0, ChipMetrics.NormalizeScale(scale));

    [Fact]
    public void NaN缩放按100percent处理()
        => Assert.Equal(1.0, ChipMetrics.NormalizeScale(double.NaN));

    [Fact]
    public void 像素换算不会向下取整()
        => Assert.Equal(36, ChipMetrics.ToPixels(20.1, 1.75)); // 35.175 必须进到 36
}
