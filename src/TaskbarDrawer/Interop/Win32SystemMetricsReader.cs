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
/// </summary>
public sealed class Win32SystemMetricsReader : ISystemMetricsReader
{
    // 8.8.8.8 的网络字节序恰好是 0x08080808，只用来让系统回答「走哪块网卡」。
    private const uint RouteProbeAddress = 0x08080808;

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

    public IReadOnlyList<NetworkInterfaceSample> ReadNetworkInterfaces()
    {
        var samples = new List<NetworkInterfaceSample>();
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

            var (received, sent) = ReadBytes(nic);
            samples.Add(new NetworkInterfaceSample(
                nic.Id,
                nic.Name,
                nic.Description,
                isUp,
                ipv4Index,
                nic.Speed,
                received,
                sent));
        }

        // 面板按「在线优先、名称排序」展示，循环切换时顺序稳定。
        return samples
            .OrderByDescending(sample => sample.IsUp)
            .ThenBy(sample => sample.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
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
