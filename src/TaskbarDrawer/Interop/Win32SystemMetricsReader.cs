using System.ComponentModel;
using System.Runtime.InteropServices;
using TaskbarDrawer.Core;

namespace TaskbarDrawer.Interop;

/// <summary>
/// Win32 计数器实现：
/// CPU 用 GetSystemTimes（和任务管理器同源，开销极低）；
/// 内存用 GlobalMemoryStatusEx；
/// 网速用 GetIfTable（MIB_IFROW 的累计字节差分，只统计 Up 且非 Loopback / Tunnel 的网卡）。
/// 旧接口的计数器是 32 位，会 4GB 回绕，所以这里按网卡做「回绕安全」的累计。
/// </summary>
public sealed class Win32SystemMetricsReader : ISystemMetricsReader
{
    private readonly Dictionary<uint, (uint In, uint Out)> _lastByIndex = new();
    private ulong _totalIn;
    private ulong _totalOut;
    private bool _hasNetworkBaseline;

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

    public (ulong Received, ulong Sent) ReadNetworkBytes()
    {
        var rows = ReadInterfaceRows();
        if (!_hasNetworkBaseline)
        {
            foreach (var row in rows)
                _lastByIndex[row.Index] = (row.InOctets, row.OutOctets);
            _hasNetworkBaseline = true;
            return (0, 0);
        }

        // 移除已经消失的网卡，避免字典越积越大。
        var alive = rows.Select(r => r.Index).ToHashSet();
        foreach (var stale in _lastByIndex.Keys.Where(index => !alive.Contains(index)).ToArray())
            _lastByIndex.Remove(stale);

        foreach (var row in rows)
        {
            if (_lastByIndex.TryGetValue(row.Index, out var last))
            {
                // 32 位计数器：unchecked 减法天然处理 4GB 回绕。
                _totalIn += unchecked(row.InOctets - last.In);
                _totalOut += unchecked(row.OutOctets - last.Out);
            }
            _lastByIndex[row.Index] = (row.InOctets, row.OutOctets);
        }

        return (_totalIn, _totalOut);
    }

    private static List<(uint Index, uint InOctets, uint OutOctets)> ReadInterfaceRows()
    {
        int size = 0;
        GetIfTable(IntPtr.Zero, ref size, false);
        if (size <= 0) throw new Win32Exception(Marshal.GetLastWin32Error());

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetIfTable(buffer, ref size, false) != 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            int count = Marshal.ReadInt32(buffer);
            var rows = new List<(uint, uint, uint)>(count);
            int rowSize = Marshal.SizeOf<MIB_IFROW>();
            IntPtr cursor = IntPtr.Add(buffer, sizeof(int));
            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MIB_IFROW>(cursor);
                cursor = IntPtr.Add(cursor, rowSize);

                // IF_OPER_STATUS_OPERATIONAL = 1；排除回环（24）与隧道（131），
                // 否则 VPN/代理会把同一份流量重复计入。
                if (row.dwOperStatus != 1) continue;
                if (row.dwType == 24 || row.dwType == 131) continue;
                rows.Add((row.dwIndex, row.dwInOctets, row.dwOutOctets));
            }
            return rows;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MIB_IFROW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string wszName;
        public uint dwIndex;
        public uint dwType;
        public uint dwMtu;
        public uint dwSpeed;
        public uint dwPhysAddrLen;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public byte[] bPhysAddr;
        public uint dwAdminStatus;
        public uint dwOperStatus;
        public uint dwLastChange;
        public uint dwInOctets;
        public uint dwOutOctets;
        public uint dwInUcastPkts;
        public uint dwInNUcastPkts;
        public uint dwInDiscards;
        public uint dwInErrors;
        public uint dwInUnknownProtos;
        public uint dwOutUcastPkts;
        public uint dwOutNUcastPkts;
        public uint dwOutDiscards;
        public uint dwOutErrors;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetIfTable(IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order);
}
