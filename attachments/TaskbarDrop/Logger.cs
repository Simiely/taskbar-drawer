using System.IO;
using System.Text;

internal sealed class Logger
{
    private readonly string directory;
    private readonly object gate = new();
    private DateTime lastCleanupDate = DateTime.MinValue;

    /// <summary>默认关闭；只在用户开启或 --probe 诊断时写盘。</summary>
    public bool Enabled { get; set; }

    public Logger(AppPaths paths, bool enabled)
    {
        directory = paths.LogDirectory;
        if (enabled) Enable();
    }

    /// <summary>运行时开启：创建日志目录并清理过期文件。</summary>
    public void Enable()
    {
        Enabled = true;
        try
        {
            Directory.CreateDirectory(directory);
            Cleanup();
            lastCleanupDate = DateTime.Today;
        }
        catch
        {
        }
    }

    private string CurrentFile => Path.Combine(directory, $"app-{DateTime.Now:yyyyMMdd}.log");

    public void WriteLine(string message)
    {
        if (!Enabled) return;

        lock (gate)
        {
            try
            {
                // 按天滚动：跨天首次写入时顺手清理 7 天前的日志
                if (lastCleanupDate != DateTime.Today)
                {
                    Cleanup();
                    lastCleanupDate = DateTime.Today;
                }

                File.AppendAllText(CurrentFile,
                    $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}", Encoding.UTF8);
            }
            catch
            {
                // 日志失败不能影响主流程
            }
        }
    }

    private void Cleanup()
    {
        var expire = DateTime.Now.AddDays(-7);
        foreach (var file in Directory.EnumerateFiles(directory, "app-*.log"))
        {
            try
            {
                if (File.GetLastWriteTime(file) < expire) File.Delete(file);
            }
            catch
            {
            }
        }
    }
}
