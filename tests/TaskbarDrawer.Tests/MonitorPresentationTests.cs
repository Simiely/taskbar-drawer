using TaskbarDrawer.Core;
using TaskbarDrawer.UI;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 任务栏统计条的文案规则：横排 / 竖排 / 宽度模板 / 告警着色。
/// 这段在启动路径上（PublishStats），以前没有任何用例，改错只会在界面上看出来。
/// </summary>
public class MonitorPresentationTests
{
    private static AppSettings Settings(bool network, bool cpu, bool memory) => new()
    {
        MonitorNetwork = network,
        MonitorCpu = cpu,
        MonitorMemory = memory,
    };

    private static SystemMetrics Metrics(double cpu = 12, double memory = 34, double up = 0, double down = 0)
        => new(cpu, memory, up, down);

    [Fact]
    public void 三项全关时横排没有文案()
    {
        var (text, segments) = MonitorPresentation.Horizontal(Metrics(), Settings(false, false, false));

        Assert.Equal(string.Empty, text);
        Assert.Empty(segments);
    }

    [Fact]
    public void 横排分段拼起来正好是显示文本()
    {
        var (text, segments) = MonitorPresentation.Horizontal(
            Metrics(cpu: 42, memory: 56, up: 1024, down: 2 * 1024), Settings(true, true, true));

        Assert.Equal(text, string.Concat(segments.Select(s => s.Text)));
    }

    [Fact]
    public void 竖排分段拼起来正好是显示文本()
    {
        var (text, segments) = MonitorPresentation.Vertical(
            Metrics(cpu: 42, memory: 56, up: 1024, down: 2 * 1024), Settings(true, true, true));

        Assert.Equal(text, string.Concat(segments.Select(s => s.Text)));
    }

    [Fact]
    public void 竖排把上下行拆成两行()
    {
        var (text, _) = MonitorPresentation.Vertical(
            Metrics(up: 1024, down: 2048), Settings(true, false, false));

        string[] lines = text.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("↑", lines[0]);
        Assert.StartsWith("↓", lines[1]);
    }

    [Theory]
    [InlineData(79, false)]
    [InlineData(80, true)]
    [InlineData(100, true)]
    public void CPU达到阈值才标红(double cpu, bool alert)
    {
        var (_, segments) = MonitorPresentation.Horizontal(Metrics(cpu: cpu), Settings(false, true, false));

        Assert.Equal(alert, Assert.Single(segments).Alert);
    }

    [Theory]
    [InlineData(79, false)]
    [InlineData(80, true)]
    public void 内存达到阈值才标红(double memory, bool alert)
    {
        var (_, segments) = MonitorPresentation.Horizontal(Metrics(memory: memory), Settings(false, false, true));

        Assert.Equal(alert, Assert.Single(segments).Alert);
    }

    [Fact]
    public void 网速永不着色()
    {
        var (_, segments) = MonitorPresentation.Horizontal(
            Metrics(up: 200L * 1024 * 1024, down: 200L * 1024 * 1024), Settings(true, false, false));

        Assert.All(segments, segment => Assert.False(segment.Alert));
    }

    [Fact]
    public void 宽度模板三项全开时按占位拼接()
    {
        Assert.Equal("↑9.99G ↓9.99G  CPU 100%  内存 100%",
            MonitorPresentation.WidthText(Settings(true, true, true)));
    }

    [Fact]
    public void 宽度模板全关时为空()
    {
        Assert.Equal(string.Empty, MonitorPresentation.WidthText(Settings(false, false, false)));
    }
}
