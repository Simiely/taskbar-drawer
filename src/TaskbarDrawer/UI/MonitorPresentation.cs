using TaskbarDrawer.Core;

namespace TaskbarDrawer.UI;

/// <summary>
/// 系统监控条的唯一文案/分段规则：横排、竖排、宽度模板、tooltip 都在这里。
/// AppShell 只负责把快照交给胶囊层，不再自己拼 UI 文本。
/// </summary>
internal static class MonitorPresentation
{
    public const string Tooltip = "系统监控：网速 / CPU / 内存，按设定间隔刷新（可在主面板关闭）";

    public static (string Text, IReadOnlyList<ChipTextSegment> Segments) Horizontal(
        SystemMetrics metrics, AppSettings settings)
    {
        var parts = new List<string>();
        var segments = new List<ChipTextSegment>();

        void Add(string part, bool alert)
        {
            if (parts.Count > 0) segments.Add(new ChipTextSegment("  ", false));
            parts.Add(part);
            segments.Add(new ChipTextSegment(part, alert));
        }

        if (settings.MonitorNetwork)
        {
            string up = SystemMetricsMath.FormatSpeed(metrics.NetUpBytesPerSecond);
            string down = SystemMetricsMath.FormatSpeed(metrics.NetDownBytesPerSecond);
            Add($"↑{up} ↓{down}", false);
        }
        if (settings.MonitorCpu)
            Add($"CPU {metrics.CpuPercent:0}%", SystemMetricsMath.IsAlert(metrics.CpuPercent));
        if (settings.MonitorMemory)
            Add($"内存 {metrics.MemoryPercent:0}%", SystemMetricsMath.IsAlert(metrics.MemoryPercent));

        return (string.Join("  ", parts), segments);
    }

    public static (string Text, IReadOnlyList<ChipTextSegment> Segments) Vertical(
        SystemMetrics metrics, AppSettings settings)
    {
        var lines = new List<string>();
        var segments = new List<ChipTextSegment>();

        void Add(string line, bool alert)
        {
            if (lines.Count > 0) segments.Add(new ChipTextSegment("\n", false));
            lines.Add(line);
            segments.Add(new ChipTextSegment(line, alert));
        }

        if (settings.MonitorNetwork)
        {
            Add($"↑ {SystemMetricsMath.FormatSpeed(metrics.NetUpBytesPerSecond)}", false);
            Add($"↓ {SystemMetricsMath.FormatSpeed(metrics.NetDownBytesPerSecond)}", false);
        }
        if (settings.MonitorCpu)
            Add($"CPU {metrics.CpuPercent:0}%", SystemMetricsMath.IsAlert(metrics.CpuPercent));
        if (settings.MonitorMemory)
            Add($"内存 {metrics.MemoryPercent:0}%", SystemMetricsMath.IsAlert(metrics.MemoryPercent));

        return (string.Join('\n', lines), segments);
    }

    /// <summary>宽度模板：取比常见值更宽的占位，数字变化时胶囊宽度不跳。</summary>
    public static string WidthText(AppSettings settings)
    {
        var parts = new List<string>();
        if (settings.MonitorNetwork) parts.Add("↑9.99G ↓9.99G");
        if (settings.MonitorCpu) parts.Add("CPU 100%");
        if (settings.MonitorMemory) parts.Add("内存 100%");
        return string.Join("  ", parts);
    }
}
