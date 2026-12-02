using System.Windows.Threading;
using TaskbarDrawer.Core;
using Xunit;

namespace TaskbarDrawer.Tests;

public class SystemMetricsTests
{
    [Fact]
    public void CpuPercent_空闲一半时为50()
    {
        // kernel 增量 100（含 idle 50），user 增量 100 → 总 200，idle 50 → 忙 75%。
        double percent = SystemMetricsMath.CpuPercent(0, 0, 0, 50, 100, 100);
        Assert.Equal(75, percent, 3);
    }

    [Fact]
    public void CpuPercent_两次采样无变化返回0()
        => Assert.Equal(0, SystemMetricsMath.CpuPercent(10, 10, 10, 10, 10, 10));

    [Fact]
    public void CpuPercent_计数器回绕按0处理()
        => Assert.Equal(0, SystemMetricsMath.CpuPercent(100, 100, 100, 5, 5, 5));

    [Fact]
    public void MemoryPercent_按总量减可用计算()
        => Assert.Equal(50, SystemMetricsMath.MemoryPercent(16UL * 1024 * 1024 * 1024, 8UL * 1024 * 1024 * 1024), 3);

    [Fact]
    public void BytesPerSecond_按时间差换算()
        => Assert.Equal(2048, SystemMetricsMath.BytesPerSecond(0, 4096, 2), 3);

    [Fact]
    public void BytesPerSecond_计数器重置返回0()
        => Assert.Equal(0, SystemMetricsMath.BytesPerSecond(4096, 0, 1));

    [Theory]
    [InlineData(0, "0.00B")]
    [InlineData(512, "512B")]
    [InlineData(1536, "1.50K")]
    [InlineData(12.5 * 1024 * 1024, "12.5M")]
    [InlineData(130 * 1024 * 1024, "130M")]
    public void FormatSpeed_自动进位(double bytes, string expected)
        => Assert.Equal(expected, SystemMetricsMath.FormatSpeed(bytes));

    [Fact]
    public void Service_首次采样只建基线()
    {
        var reader = new FakeReader();
        var now = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        using var service = new SystemMetricsService(Dispatcher.CurrentDispatcher, reader, () => now);
        int updates = 0;
        service.Updated += _ => updates++;

        service.Poll();

        Assert.Equal(0, updates);
        Assert.Equal(0, service.Current.CpuPercent);
    }

    [Fact]
    public void Service_第二次采样产出差分()
    {
        var reader = new FakeReader();
        var now = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        using var service = new SystemMetricsService(Dispatcher.CurrentDispatcher, reader, () => now);

        service.Poll();
        now = now.AddSeconds(1);
        reader.Cpu = (50, 100, 100);
        reader.Memory = (1000, 250);
        reader.Network = (4096, 2048);
        service.Poll();

        Assert.Equal(75, service.Current.CpuPercent, 3);
        Assert.Equal(75, service.Current.MemoryPercent, 3);
        Assert.Equal(4096, service.Current.NetDownBytesPerSecond, 3);
        Assert.Equal(2048, service.Current.NetUpBytesPerSecond, 3);
    }

    private sealed class FakeReader : ISystemMetricsReader
    {
        public (ulong Idle, ulong Kernel, ulong User) Cpu { get; set; }
        public (ulong Total, ulong Available) Memory { get; set; } = (1000, 500);
        public (ulong Received, ulong Sent) Network { get; set; }

        public (ulong Idle, ulong Kernel, ulong User) ReadCpuTimes() => Cpu;
        public (ulong Total, ulong Available) ReadMemory() => Memory;
        public (ulong Received, ulong Sent) ReadNetworkBytes() => Network;
    }
}
