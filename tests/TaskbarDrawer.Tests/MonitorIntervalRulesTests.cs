using TaskbarDrawer.Core;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 刷新间隔规则：以前 AppSettings 夹 1–10、SystemMetricsService 再夹一次、面板自己存 {1,2,5}。
/// 现在统一由 MonitorIntervalRules 决定，这三个入口共用同一份用例。
/// </summary>
public class MonitorIntervalRulesTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(1, 1)]
    [InlineData(5, 5)]
    [InlineData(10, 10)]
    [InlineData(11, 10)]
    public void 统一夹取到一到十秒(int input, int expected)
        => Assert.Equal(expected, MonitorIntervalRules.Normalize(input));

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 5)]
    [InlineData(5, 1)]
    [InlineData(3, 1)]
    [InlineData(0, 1)]
    public void 面板档位按一_二_五循环(int current, int next)
        => Assert.Equal(next, MonitorIntervalRules.Next(current));

    [Fact]
    public void 摘要统一用秒()
    {
        Assert.Equal("1 秒", MonitorIntervalRules.Describe(1));
        Assert.Equal("5 秒", MonitorIntervalRules.Describe(5));
    }

    // 默认值只能有一个源：改了 AppSettings 就必须把这里一起改，否则两处会悄悄分叉。
    [Fact]
    public void 默认刷新间隔为两秒()
        => Assert.Equal(2, new AppSettings().MonitorIntervalSeconds);
}
