using System.Globalization;

namespace TaskbarDrawer.Core;

/// <summary>一次采样结果：CPU / 内存百分比 + 网速（字节/秒）+ 当前统计的网卡名。</summary>
public readonly record struct SystemMetrics(
    double CpuPercent,
    double MemoryPercent,
    double NetUpBytesPerSecond,
    double NetDownBytesPerSecond,
    string NetworkName = "");

/// <summary>
/// 指标换算的纯规则：差分、回绕保护、百分比夹取。抽出来便于用假时钟单测，
/// 不依赖真实系统计数器。
/// </summary>
public static class SystemMetricsMath
{
    /// <summary>CPU / 内存占用达到这个百分比就标红告警（网速不告警）。</summary>
    public const int AlertPercent = 80;

    /// <summary>该指标是否需要标红。</summary>
    public static bool IsAlert(double percent) => percent >= AlertPercent;
    /// <summary>
    /// CPU 占用：GetSystemTimes 的 kernel 时间包含 idle，所以总量是 kernel+user 的增量，
    /// 空闲占比 = idle 增量 / 总量。计数器没动（两次采样太近）时返回 0。
    /// </summary>
    public static double CpuPercent(
        ulong previousIdle, ulong previousKernel, ulong previousUser,
        ulong idle, ulong kernel, ulong user)
    {
        // 计数器回绕 / 系统恢复后重置：当成无效样本。
        if (kernel < previousKernel || user < previousUser || idle < previousIdle) return 0;

        ulong total = (kernel - previousKernel) + (user - previousUser);
        if (total == 0) return 0;

        ulong idleDelta = idle - previousIdle;
        double busy = 1.0 - (double)idleDelta / total;
        return Math.Clamp(busy * 100.0, 0, 100);
    }

    /// <summary>内存占用百分比；总量为 0 时返回 0。</summary>
    public static double MemoryPercent(ulong totalBytes, ulong availableBytes)
    {
        if (totalBytes == 0) return 0;
        ulong used = totalBytes > availableBytes ? totalBytes - availableBytes : 0;
        return Math.Clamp((double)used / totalBytes * 100.0, 0, 100);
    }

    /// <summary>字节计数器差分 → 每秒速率；计数器变小（网卡重置）按 0 处理。</summary>
    public static double BytesPerSecond(ulong previous, ulong current, double seconds)
    {
        if (seconds <= 0 || current < previous) return 0;
        return (current - previous) / seconds;
    }

    /// <summary>任务栏上的数值格式：K/M/G，保留一位小数（小于 10 时）。</summary>
    public static string FormatSpeed(double bytesPerSecond)
    {
        double value = Math.Max(0, bytesPerSecond);
        string[] units = { "B", "K", "M", "G" };
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        string text = value >= 100 ? value.ToString("0", CultureInfo.InvariantCulture)
            : value >= 10 ? value.ToString("0.0", CultureInfo.InvariantCulture)
            : value.ToString("0.00", CultureInfo.InvariantCulture);
        return text + units[unit];
    }
}
