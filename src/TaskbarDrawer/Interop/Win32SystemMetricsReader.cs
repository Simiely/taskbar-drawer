using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using TaskbarDrawer.Core;

namespace TaskbarDrawer.Interop;

/// <summary>
/// 系统计数器实现：
/// CPU 用 GetSystemTimes（和任务管理器同源，开销极低）；
/// 内存用 GlobalMemoryStatusEx；
/// 网速用 .NET NetworkInterface 的 64 位累计字节（IPv4 + IPv6 求和），
/// 默认路由网卡用 GetBestInterface 识别（8.8.8.8 只作探针地址）。
///
/// 网卡元数据缓存 30 秒；每秒只读目标网卡的累计字节，避免每秒枚举所有网卡。
/// 网络地址 / 可用性变化时立即失效缓存。
/// </summary>
public sealed class Win32SystemMetricsReader : ISystemMetricsReader, IDisposable
{
    // 8.8.8.8 的网络字节序恰好是 0x08080808，只用来让系统回答「走哪块网卡」。
    private const uint RouteProbeAddress = 0x08080808;
    private static readonly TimeSpan CatalogTtl = TimeSpan.FromSeconds(30);

    private readonly object _catalogGate = new();
    private IReadOnlyList<NetworkInterfaceSample> _cachedSamples;
    private Dictionary<string, NetworkInterface> _cachedInterfaces;
    private DateTime _cacheAt;
    private bool _subscribed;
    private bool _disposed;

    public Win32SystemMetricsReader()
    {
        try
        {
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            _subscribed = true;
        }
        catch
        {
            // 某些环境不允许订阅网络变化；缓存 30 秒到期后仍会自行刷新。
        }
    }

    private void OnNetworkChanged(object sender, EventArgs e) => InvalidateCatalog();
    private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e) => InvalidateCatalog();

    private void InvalidateCatalog()
    {
        lock (_catalogGate)
        {
            _cachedSamples = null;
            _cachedInterfaces = null;
            _cacheAt = default;
        }
    }

    public (ulong Idle, ulong Kernel, ulong User) ReadCpuTimes()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return (ToUInt64(idle), ToUInt64(kernel), ToUInt64(user));
    }

    public (ulong Total, ulong Available) ReadMemory()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return (status.ullTotalPhys, status.ullAvailPhys);
    }

    /// <summary>完整枚举（含实时字节），供面板网卡菜单与无默认路由回退使用。</summary>
    public IReadOnlyList<NetworkInterfaceSample> ReadNetworkInterfaces() => RefreshCatalog(refreshBytes: true);

    /// <summary>缓存的网卡元数据；累计字节可能不是最新的，仅用于选卡。</summary>
    public IReadOnlyList<NetworkInterfaceSample> ReadNetworkInterfaceCatalog() => RefreshCatalog(refreshBytes: false);

    private IReadOnlyList<NetworkInterfaceSample> RefreshCatalog(bool refreshBytes)
    {
        lock (_catalogGate)
        {
            if (!refreshBytes && _cachedSamples != null && DateTime.UtcNow - _cacheAt < CatalogTtl)
                return _cachedSamples;

            var samples = new List<NetworkInterfaceSample>();
            var interfaces = new Dictionary<string, NetworkInterface>(StringComparer.OrdinalIgnoreCase);
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                // 回环 / 隧道不是真实出口，算进去会把同一份流量重复统计。
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                bool isUp = nic.OperationalStatus == OperationalStatus.Up;
                int ipv4Index = ReadIpv4Index(nic);

                // 过滤驱动的影子接口（如「以太网-WFP Native MAC Layer…」）通常是 Down 且没有 IPv4 索引，
                // 不排除会把同一个适配器列出五六次。
                if (!isUp && ipv4Index == 0) continue;

                ulong received = 0;
                ulong sent = 0;
                if (refreshBytes)
                    (received, sent) = ReadBytes(nic);
                else if (_cachedSamples != null)
                {
                    foreach (var old in _cachedSamples)
                    {
                        if (string.Equals(old.Id, nic.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            received = old.Received;
                            sent = old.Sent;
                            break;
                        }
                    }
                }

                samples.Add(new NetworkInterfaceSample(
                    nic.Id,
                    nic.Name,
                    nic.Description,
                    isUp,
                    ipv4Index,
                    nic.Speed,
                    received,
                    sent));
                interfaces[nic.Id] = nic;
            }

            // 面板按「在线优先、名称排序」展示，循环切换时顺序稳定。
            var ordered = samples
                .OrderByDescending(sample => sample.IsUp)
                .ThenBy(sample => sample.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            _cachedSamples = ordered;
            _cachedInterfaces = interfaces;
            _cacheAt = DateTime.UtcNow;
            return ordered;
        }
    }

    /// <summary>只读指定网卡的当前累计字节，不重枚举全部网卡。</summary>
    public (ulong Received, ulong Sent) ReadNetworkBytes(string id)
    {
        if (string.IsNullOrEmpty(id)) return (0, 0);
        _ = ReadNetworkInterfaceCatalog();
        NetworkInterface nic;
        lock (_catalogGate)
        {
            if (_cachedInterfaces == null || !_cachedInterfaces.TryGetValue(id, out nic)) return (0, 0);
        }
        return ReadBytes(nic);
    }

    public int ReadDefaultRouteInterfaceIndex()
    {
        // 返回 0 (NO_ERROR) 时 pdwBestIfIndex 就是默认出口网卡的 IPv4 索引；
        // 没有路由（完全断网）时返回错误码，交给规则层回退「流量最大的在线网卡」。
        return GetBestInterface(RouteProbeAddress, out uint index) == 0 ? (int)index : 0;
    }

    private static int ReadIpv4Index(NetworkInterface nic)
    {
        try
        {
            return nic.GetIPProperties().GetIPv4Properties()?.Index ?? 0;
        }
        catch (NetworkInformationException)
        {
            return 0;
        }
        catch (PlatformNotSupportedException)
        {
            return 0;
        }
    }

    /// <summary>
    /// 读一块网卡的 64 位累计字节（GetIPStatistics 已包含该接口全部流量）；
    /// 取不到时按 0 处理，不让单块网卡拖垮整轮采样。
    /// </summary>
    private static (ulong Received, ulong Sent) ReadBytes(NetworkInterface nic)
    {
        try
        {
            var stats = nic.GetIPStatistics();
            return (ToUInt64(stats.BytesReceived), ToUInt64(stats.BytesSent));
        }
        catch (NetworkInformationException)
        {
            return (0, 0);
        }
        catch (PlatformNotSupportedException)
        {
            return (0, 0);
        }
    }

    private static ulong ToUInt64(long value) => value <= 0 ? 0 : (ulong)value;

    private static ulong ToUInt64(FILETIME time)
        => ((ulong)time.High << 32) | time.Low;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_subscribed)
        {
            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
            _subscribed = false;
        }
        InvalidateCatalog();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint dwDestAddr, out uint pdwBestIfIndex);
}
