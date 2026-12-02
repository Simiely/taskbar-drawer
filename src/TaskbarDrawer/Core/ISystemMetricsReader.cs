namespace TaskbarDrawer.Core;

/// <summary>
/// 系统计数器的读取端口。真实实现走 Win32；单测注入假计数器验证差分逻辑。
/// 所有方法都允许抛异常，服务层统一兜底。
/// </summary>
public interface ISystemMetricsReader
{
    /// <summary>GetSystemTimes 的原始累计值（100ns 单位）。</summary>
    (ulong Idle, ulong Kernel, ulong User) ReadCpuTimes();

    /// <summary>物理内存总量 / 可用量（字节）。</summary>
    (ulong Total, ulong Available) ReadMemory();

    /// <summary>所有在线网卡的累计收 / 发字节数。</summary>
    (ulong Received, ulong Sent) ReadNetworkBytes();
}
