using System.Collections.Concurrent;
using System.IO;
using System.Text;
using TaskbarDrawer.Interop;

namespace TaskbarDrawer;

/// <summary>
/// 诊断日志：默认写在<b>程序所在目录</b>的 logs\app-yyyyMMdd.log（按天一个文件）。
/// 日志先入有界队列，由后台线程按批落盘；写不进去时保持静默，绝不影响主流程。
/// 超过 1 天的旧日志在启动与跨天时自动删除；退出前会 flush 已排队日志。
/// </summary>
public static class Diagnostics
{
    private const int MaxQueuedLines = 2048;
    private const int MaxBatchLines = 64;

    private static readonly object WriteLock = new();
    private static readonly BlockingCollection<string> Queue = new(MaxQueuedLines);
    private static readonly Thread Writer = new(WriteLoop)
    {
        IsBackground = true,
        Name = "TaskbarDrawer.LogWriter"
    };

    private static Action _rescue;
    private static string _folder;
    private static string _day;
    private static volatile bool _flushed;

    static Diagnostics()
    {
        Writer.Start();
        // ProcessExit 只在「托管正常退出」时跑（Main 返回 / Environment.Exit）。
        // 被 TerminateProcess 强杀时不会执行——用它区分「自己退」和「被外部结束」。
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            Trace("app", "ProcessExit（托管正常退出路径）");
            Flush();
        };
    }

    /// <summary>日志目录；首次使用时探测可写性（程序目录优先）。</summary>
    private static string Folder
    {
        get
        {
            lock (WriteLock)
            {
                return _folder ??= ResolveFolder();
            }
        }
    }

    public static void Init()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            RunRescue();
            Crash("unhandled", e.ExceptionObject as Exception);
            Write("unhandled", e.ExceptionObject as Exception);
            Flush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            Crash("unobserved", e.Exception);
            Write("unobserved", e.Exception);
        };

        // 先落一行启动横幅再打环境：用户复测后只需要把这一个文件发回来。
        Info("app", $"==== 启动 {Version()} pid={Environment.ProcessId} 提权={NativeMethods.IsCurrentProcessElevated} ====");
        Info("app", $"程序目录={AppContext.BaseDirectory} 日志目录={Folder} 参数={string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}");
        Info("app", $"OS={Environment.OSVersion} 64位={Environment.Is64BitProcess} CPU={Environment.ProcessorCount} 屏幕={DescribeScreens()}");
    }

    public static void RegisterRescue(Action rescue) => _rescue = rescue;

    public static void HandleDispatcherException(Exception exception)
        => HandleCrashException("dispatcher", exception);

    /// <summary>任何全局异常兜底都走这里：先同步落盘，再进异步队列。</summary>
    public static void HandleCrashException(string scope, Exception exception)
    {
        RunRescue();
        Crash(scope, exception);
        Write(scope, exception);
        Flush();
    }

    /// <summary>
    /// 崩溃路径专用：绕过异步队列，立即同步写独立 crash 日志。
    /// 异步队列在进程被 Environment.Exit / 破坏性异常终止时会丢掉未落盘的行，
    /// 这条同步写是崩溃现场的最后防线。
    /// </summary>
    public static void Crash(string scope, Exception exception)
    {
        try
        {
            string folder = Folder;
            string path = Path.Combine(folder, $"crash-{DateTime.Now:yyyyMMdd}.log");
            var sb = new StringBuilder();
            sb.Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{scope}] pid={Environment.ProcessId} v={Version()}{Environment.NewLine}");
            sb.Append(exception?.ToString() ?? "(no exception object)");
            sb.AppendLine();
            sb.AppendLine("----");
            lock (WriteLock) { File.AppendAllText(path, sb.ToString(), Encoding.UTF8); }
        }
        catch { /* 崩溃路径绝不再抛异常 */ }
    }

    private static void RunRescue()
    {
        try { _rescue?.Invoke(); } catch { /* 崩溃路径不再抛异常 */ }
    }

    /// <summary>记录一条关键决策（启动 / 收纳 / 恢复 / 展开 / 单窗口）。</summary>
    public static void Info(string scope, string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        Append($"[{scope}] {message}");
    }

    /// <summary>
    /// 临时诊断埋点：同步直写 trace-yyyyMMdd.log，绕过异步队列，
    /// 保证进程被硬终止时也能看到最后执行到哪一步。定位完成后移除。
    /// </summary>
    public static void Trace(string scope, string message)
    {
        try
        {
            string path = Path.Combine(Folder, $"trace-{DateTime.Now:yyyyMMdd}.log");
            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [T{Environment.CurrentManagedThreadId:D3}] [{scope}] {message}{Environment.NewLine}";
            lock (WriteLock) { File.AppendAllText(path, line, Encoding.UTF8); }
        }
        catch { /* 诊断日志绝不影响主流程 */ }
    }

    /// <summary>记录一次「已就地隔离」的局部异常：调用方会继续运行，这里只负责留证据。</summary>
    public static void Write(string scope, Exception exception)
    {
        if (exception == null) return;
        Append($"[{scope}] {exception}");
    }

    private static void Append(string line)
    {
        if (_flushed) return;
        var stamped = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [T{Environment.CurrentManagedThreadId:D3}] {line}{Environment.NewLine}";
        // 队列满时丢日志，不允许日志反过来阻塞业务线程。
        _ = Queue.TryAdd(stamped);
    }

    private static void WriteLoop()
    {
        foreach (var first in Queue.GetConsumingEnumerable())
        {
            var batch = new List<string>(MaxBatchLines) { first };
            while (batch.Count < MaxBatchLines && Queue.TryTake(out var next))
                batch.Add(next);
            WriteBatch(batch);
        }
    }

    private static void WriteBatch(List<string> batch)
    {
        try
        {
            string folder = Folder;
            string day = DateTime.Now.ToString("yyyyMMdd");
            if (!string.Equals(day, _day, StringComparison.Ordinal))
            {
                // 跨天：换新文件，顺手清掉超过 1 天的旧日志（一天只做一次）。
                _day = day;
                DeleteExpired(folder);
            }

            var builder = new StringBuilder();
            foreach (var line in batch) builder.Append(line);
            File.AppendAllText(Path.Combine(folder, $"app-{day}.log"), builder.ToString(), Encoding.UTF8);
        }
        catch
        {
            // 日志写不进去时保持静默：这条路径可能在处理异常，不能反过来把进程带走。
        }
    }

    /// <summary>退出前把队列里剩下的日志写完；最多等 2 秒，避免卡死退出流程。</summary>
    private static void Flush()
    {
        if (_flushed) return;
        _flushed = true;
        try { Queue.CompleteAdding(); } catch { /* 重复调用 */ }
        try { Writer.Join(TimeSpan.FromSeconds(2)); } catch { /* 退出路径不抛异常 */ }
    }

    /// <summary>只保留最近 1 天的日志文件；更早的整份删除（含旧版 error-*.log）。</summary>
    private static void DeleteExpired(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            DateTime cutoff = DateTime.Now.AddDays(-1);
            foreach (var file in new DirectoryInfo(folder).GetFiles("*.log"))
            {
                try
                {
                    if (file.LastWriteTime < cutoff) file.Delete();
                }
                catch
                {
                    // 正被别的实例 / 查看器占用：下一轮再删。
                }
            }
        }
        catch
        {
            // 目录读不动不影响写当前日志。
        }
    }

    /// <summary>程序目录优先，不可写时退回 LocalAppData；返回实际选中的目录。</summary>
    private static string ResolveFolder()
    {
        string local = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskbarDrawer", "logs");
        foreach (string candidate in new[] { Path.Combine(AppContext.BaseDirectory, "logs"), local })
        {
            if (CanWrite(candidate)) return candidate;
        }
        return local;
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string Version()
    {
        var attribute = (System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
            typeof(Diagnostics).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
        return string.IsNullOrWhiteSpace(attribute?.InformationalVersion) ? "unknown" : attribute.InformationalVersion;
    }

    /// <summary>显示器布局：设备名 / 全屏矩形 / 工作区 / DPI / 是否主屏。跨屏问题先看这一行。</summary>
    private static string DescribeScreens()
    {
        var parts = new List<string>();
        try
        {
            foreach (var monitor in NativeMethods.AllMonitors())
            {
                parts.Add($"{monitor.szDevice} bounds={monitor.rcMonitor} work={monitor.rcWork} " +
                          $"dpi={NativeMethods.DpiOfDevice(monitor.szDevice)} primary={NativeMethods.IsPrimary(monitor)}");
            }
        }
        catch
        {
            // 显示器信息只用于诊断，读不到就少一行。
        }
        return parts.Count == 0 ? "(未读到)" : string.Join(" | ", parts);
    }
}
