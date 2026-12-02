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

    [Theory]
    [InlineData(79.9, false)]
    [InlineData(80, true)]
    [InlineData(100, true)]
    public void IsAlert_达到80才告警(double percent, bool expected)
        => Assert.Equal(expected, SystemMetricsMath.IsAlert(percent));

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
        reader.DefaultInterfaceIndex = 12;
        reader.Interfaces.Add(Sample("nic-1", true, 12, 0, 0, "以太网"));
        var now = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        using var service = new SystemMetricsService(Dispatcher.CurrentDispatcher, reader, () => now);

        service.Poll();
        now = now.AddSeconds(1);
        reader.Cpu = (50, 100, 100);
        reader.Memory = (1000, 250);
        reader.Interfaces[0] = reader.Interfaces[0] with { Received = 4096, Sent = 2048 };
        service.Poll();

        Assert.Equal(75, service.Current.CpuPercent, 3);
        Assert.Equal(75, service.Current.MemoryPercent, 3);
        Assert.Equal(4096, service.Current.NetDownBytesPerSecond, 3);
        Assert.Equal(2048, service.Current.NetUpBytesPerSecond, 3);
        Assert.Equal("以太网", service.Current.NetworkName);
    }

    [Fact]
    public void Service_手动切换网卡后重建网络基线()
    {
        var reader = new FakeReader();
        reader.DefaultInterfaceIndex = 12;
        reader.Interfaces.Add(Sample("nic-1", true, 12, 0, 0, "以太网"));
        reader.Interfaces.Add(Sample("nic-2", true, 22, 0, 0, "WLAN"));
        var now = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        using var service = new SystemMetricsService(Dispatcher.CurrentDispatcher, reader, () => now);

        // 基线走默认路由网卡（nic-1）。
        service.Poll();
        now = now.AddSeconds(1);
        reader.Interfaces[0] = reader.Interfaces[0] with { Received = 4096 };
        service.Poll();
        Assert.Equal(4096, service.Current.NetDownBytesPerSecond, 3);

        // 手动切到 nic-2：这一轮网速归零，只重建基线，不能拿两块网卡的累计值相减。
        service.PreferredNetworkInterface = "nic-2";
        now = now.AddSeconds(1);
        reader.Interfaces[1] = reader.Interfaces[1] with { Received = 9000 };
        service.Poll();
        Assert.Equal(0, service.Current.NetDownBytesPerSecond);
        Assert.Equal("WLAN", service.Current.NetworkName);

        now = now.AddSeconds(1);
        reader.Interfaces[1] = reader.Interfaces[1] with { Received = 12000 };
        service.Poll();
        Assert.Equal(3000, service.Current.NetDownBytesPerSecond, 3);
    }

    [Fact]
    public void Pick_手动网卡在线时优先于默认路由()
    {
        var samples = new[]
        {
            Sample("nic-1", true, 12, 100),
            Sample("nic-2", true, 22, 50)
        };
        Assert.Equal("nic-2", NetworkInterfaceRules.Pick(samples, 12, "nic-2")?.Id);
    }

    [Fact]
    public void Pick_手动网卡断开时仍保持选择()
    {
        var samples = new[]
        {
            Sample("nic-1", true, 12, 100),
            Sample("nic-2", false, 22, 50)
        };
        Assert.Equal("nic-2", NetworkInterfaceRules.Pick(samples, 12, "nic-2")?.Id);
    }

    [Fact]
    public void Pick_手动网卡被移除时回退默认路由()
    {
        var samples = new[]
        {
            Sample("nic-1", true, 12, 100),
            Sample("nic-2", true, 22, 50)
        };
        Assert.Equal("nic-1", NetworkInterfaceRules.Pick(samples, 12, "nic-removed")?.Id);
    }

    [Fact]
    public void Pick_无默认路由时选流量最大的在线网卡()
    {
        var samples = new[]
        {
            Sample("nic-1", true, 12, 100),
            Sample("nic-2", true, 22, 900),
            Sample("nic-3", false, 32, 9999)
        };
        Assert.Equal("nic-2", NetworkInterfaceRules.Pick(samples, 0, "")?.Id);
    }

    [Fact]
    public void Pick_没有在线网卡时返回null()
    {
        var samples = new[] { Sample("nic-1", false, 12, 100) };
        Assert.Null(NetworkInterfaceRules.Pick(samples, 0, ""));
    }

    [Fact]
    public void SpeedTracker_第一次采样为0_第二次按时间差计算()
    {
        var tracker = new NetworkSpeedTracker();
        var nic = Sample("nic-1", true, 12, 0, 0, "以太网");
        var now = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);

        var first = tracker.Sample(new[] { nic }, now);
        Assert.Equal(0, first[0].DownBytesPerSecond);

        now = now.AddSeconds(2);
        nic = nic with { Received = 8192, Sent = 4096 };
        var second = tracker.Sample(new[] { nic }, now);
        Assert.Equal(4096, second[0].DownBytesPerSecond, 3);
        Assert.Equal(2048, second[0].UpBytesPerSecond, 3);
    }

    [Fact]
    public void SpeedTracker_网卡消失后重新出现时重建基线()
    {
        var tracker = new NetworkSpeedTracker();
        var nic = Sample("nic-1", true, 12, 0, 0, "以太网");
        var now = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        tracker.Sample(new[] { nic }, now);

        now = now.AddSeconds(1);
        tracker.Sample(Array.Empty<NetworkInterfaceSample>(), now);

        now = now.AddSeconds(1);
        nic = nic with { Received = 9000 };
        var again = tracker.Sample(new[] { nic }, now);
        Assert.Equal(0, again[0].DownBytesPerSecond);
    }

    private static NetworkInterfaceSample Sample(
        string id, bool up, int index, ulong received = 0, ulong sent = 0, string? name = null)
        => new(id, name ?? id, id, up, index, 1_000_000_000, received, sent);

    private sealed class FakeReader : ISystemMetricsReader
    {
        public (ulong Idle, ulong Kernel, ulong User) Cpu { get; set; }
        public (ulong Total, ulong Available) Memory { get; set; } = (1000, 500);
        public List<NetworkInterfaceSample> Interfaces { get; } = new();
        public int DefaultInterfaceIndex { get; set; }

        public (ulong Idle, ulong Kernel, ulong User) ReadCpuTimes() => Cpu;
        public (ulong Total, ulong Available) ReadMemory() => Memory;
        public IReadOnlyList<NetworkInterfaceSample> ReadNetworkInterfaces() => Interfaces;
        public int ReadDefaultRouteInterfaceIndex() => DefaultInterfaceIndex;
    }
}
