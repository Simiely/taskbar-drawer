#nullable enable
using System.Diagnostics;

namespace TaskbarDrawer.Core.Drop;

/// <summary>按按钮名匹配运行中的窗口进程，作为标识与快捷方式都缺失时的兜底。</summary>
internal sealed class ProcessResolver
{
    private const int MinimumScore = 250;

    private readonly DropLog log;
    private readonly Dictionary<string, (string? Description, string? Product)> metadata = new();
    private readonly object gate = new();

    public ProcessResolver(DropLog log) => this.log = log;

    public LaunchTarget? Resolve(string buttonName)
    {
        (string Path, int Score, string Label)? best = null;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == Environment.ProcessId) continue;
                if (process.MainWindowHandle == IntPtr.Zero) continue;

                var path = process.MainModule?.FileName;
                if (string.IsNullOrEmpty(path)) continue;

                var (description, product) = ReadMetadata(path);
                var score = new[] { process.MainWindowTitle, description, product, process.ProcessName }
                    .Max(candidate => ButtonName.Score(buttonName, candidate));
                if (score <= 0) continue;

                if (best == null || score > best.Value.Score)
                    best = (path, score, $"{process.ProcessName} | title='{process.MainWindowTitle}' desc='{description}'");
            }
            catch
            {
                // 受保护进程读不到信息，跳过
            }
        }

        if (best is { Score: >= MinimumScore })
        {
            log.WriteLine($"进程匹配 score={best.Value.Score} {best.Value.Label} -> {best.Value.Path}");
            return LaunchTarget.Exe(best.Value.Path);
        }

        if (best != null) log.WriteLine($"进程匹配过弱: score={best.Value.Score} {best.Value.Label}");
        return null;
    }

    private (string? Description, string? Product) ReadMetadata(string path)
    {
        lock (gate)
        {
            if (metadata.TryGetValue(path, out var cached)) return cached;
        }

        string? description = null;
        string? product = null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            description = info.FileDescription;
            product = info.ProductName;
        }
        catch
        {
        }

        var value = (description, product);
        lock (gate) metadata[path] = value;
        return value;
    }
}