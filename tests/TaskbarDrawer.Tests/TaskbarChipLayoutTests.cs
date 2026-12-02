using TaskbarDrawer.UI;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>竖排任务栏的尺寸规则：监控条行高随行数走，胶囊高度由样式决定。</summary>
public class TaskbarChipLayoutTests
{
    [Theory]
    [InlineData("↑ 1.2M", 22)]
    [InlineData("↑ 1.2M\n↓ 8.4M", 36)]
    [InlineData("↑ 1.2M\n↓ 8.4M\nC 23%", 50)]
    [InlineData("↑ 1.2M\n↓ 8.4M\nC 23%\nM 61%", 64)]
    public void 竖排监控条高度按行数自适应(string text, int expected)
        => Assert.Equal(expected, TaskbarChipLayer.VerticalStatsHeight(text));

    [Theory]
    [InlineData(true, 48, 36)]
    [InlineData(true, 100, 88)]
    [InlineData(false, 48, 42)]
    [InlineData(false, 100, 42)]
    public void 竖排胶囊高度按样式与任务栏宽度(bool badgeOnly, int barWidth, int expected)
        => Assert.Equal(expected, TaskbarChipLayer.VerticalChipHeight(badgeOnly, barWidth));
}
