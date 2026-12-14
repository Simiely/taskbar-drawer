using System.Text;
using System.Windows;
using TaskbarDrawer.Core;
using TaskbarDrawer.Interop;

namespace TaskbarDrawer;

public static class Program
{
    private const string MutexName = @"Local\TaskbarDrawer.SingleInstance";

    /// <summary>第二个实例通过 Set 这个命名事件，让已运行的实例弹出主面板。</summary>
    public const string ShowPanelEventName = @"Local\TaskbarDrawer.ShowPanel";

    [STAThread]
    public static int Main(string[] args)
    {
        string first = args.Length > 0 ? args[0] : "";

        if (first is "--probe" or "--help" or "-h" or "/?")
        {
            AttachConsoleForOutput();
            return first == "--probe" ? RunProbe() : PrintUsage();
        }

        Diagnostics.Init();

        // 「以管理员身份重启」时旧实例还没退干净：等它释放单实例互斥体再接管。
        // 否则新实例会把自己当成「第二次启动」，唤起旧实例后自己退出，看起来像重启失败。
        bool elevatedRestart = first is "--elevated-restart";
        var mutex = AcquireSingleInstance(elevatedRestart, out bool createdNew);
        if (!createdNew)
        {
            mutex?.Dispose();
            AttachConsoleForOutput();
            Console.WriteLine("任务栏收纳已在运行，已唤起主面板。");
            SignalExistingInstance();
            return 0;
        }

        using (mutex)
        {
            // 常驻程序：只在托盘 + 任务栏小条里出现，主线程跑 WPF 消息循环。
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var shell = new AppShell();
            Diagnostics.RegisterRescue(shell.EmergencyRelease);

            app.DispatcherUnhandledException += (_, e) =>
            {
                // 按「可恢复 / 不可恢复」分流，而不是一律杀掉常驻进程。
                // 依据微软《应用程序管理概述》给的策略：可恢复 → 记录 + Handled=true 继续；
                // 不可恢复 → 记录后有序关闭。退出走 Application.Shutdown(1) 而不是
                // Environment.Exit：后者跳过 Exit() 清理，会把收纳中的窗口留在隐藏状态。
                Diagnostics.HandleDispatcherException(e.Exception);
                e.Handled = true;

                if (!IsFatal(e.Exception)) return;

                try { app.Shutdown(1); }
                catch { Environment.Exit(1); }   // 连有序关闭都做不到时才硬退
            };

            shell.Initialize();

            int exitCode = app.Run();
            // 唯一一行退出遥测：进程下一次「消失」时，能立刻区分「自己退」与「被外部结束」。
            // 被 TerminateProcess 强杀时这行不会执行，正是它作为判据的价值。
            Diagnostics.Info("app", $"消息循环结束，退出码 {exitCode}");
            return exitCode;
        }
    }

    /// <summary>
    /// 出现这些异常说明进程状态已经不可信，继续跑只会制造更难查的失败，应当有序退出。
    /// 其余异常（空引用、越界、I/O 失败等）一律视为单次操作失败：记录后继续。
    /// </summary>
    internal static bool IsFatal(Exception exception)
        => exception is OutOfMemoryException
            or AccessViolationException
            or StackOverflowException
            or System.Runtime.InteropServices.SEHException
            or BadImageFormatException;

    /// <summary>
    /// 取单实例互斥体。waitForPrevious 为 true（提权重启）时最多等 10 秒，
    /// 让旧实例走完退出流程；普通启动只试一次，拿到已存在就返回 false。
    /// </summary>
    private static Mutex AcquireSingleInstance(bool waitForPrevious, out bool createdNew)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(waitForPrevious ? 10000 : 0);
        while (true)
        {
            var mutex = new Mutex(true, MutexName, out createdNew);
            if (createdNew) return mutex;
            mutex.Dispose();
            if (DateTime.UtcNow >= deadline) return null;
            Thread.Sleep(100);
        }
    }

    /// <summary>通知已运行的实例打开主面板（不依赖窗口广播，消息专用窗口收不到 HWND_BROADCAST）。</summary>
    private static void SignalExistingInstance()
    {
        // 已运行实例可能在启动早期还没创建事件：短暂重试，避免第二次启动静默无反应。
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(ShowPanelEventName, out var signal))
                {
                    using (signal) signal.Set();
                    return;
                }
            }
            catch
            {
                // 唤起失败不影响「已在运行」这一事实。
                return;
            }

            Thread.Sleep(100);
        }
    }

    /// <summary>WinExe 没有自带控制台：挂到调用方的控制台上，让 --probe 的输出可见。</summary>
    private static void AttachConsoleForOutput()
    {
        try
        {
            NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS);
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // 没有父控制台（例如从资源管理器启动）时忽略。
        }
    }

    private static int PrintUsage()
    {
        Console.WriteLine("任务栏收纳 TaskbarDrawer");
        Console.WriteLine("  TaskbarDrawer.exe             启动（常驻托盘；再次启动会唤起主面板）");
        Console.WriteLine("  TaskbarDrawer.exe --probe     只读打印候选窗口，不移动 / 不隐藏任何窗口");
        Console.WriteLine("  Ctrl+Alt+Shift+D               新建场景（收起当前显示器上的窗口）/ 没窗口时展开最近的场景");
        Console.WriteLine("  左键单击托盘图标               切换单窗口模式（双击打开主面板）");
        return 0;
    }

    private static int RunProbe()
    {
        var list = WindowEnumerator.Enumerate(includeMinimized: false);
        Console.WriteLine($"候选窗口 {list.Count} 个（可见 / 有标题 / 非工具窗 / 非 cloaked / 非本程序 / 非 shell / 非弹窗）");
        Console.WriteLine("句柄        PID     类名                          矩形(屏幕坐标)             标题");
        foreach (var item in list.OrderBy(w => w.Rect.Left).ThenBy(w => w.Rect.Top))
        {
            string title = item.Title.Length > 40 ? item.Title[..40] + "…" : item.Title;
            Console.WriteLine(
                $"0x{item.Handle.ToInt64():X8}  {item.ProcessId,-6}  {item.ClassName,-28}  " +
                $"{item.Rect.Left},{item.Rect.Top} {item.Rect.Width}x{item.Rect.Height,-10}  {title}");
        }

        // 「为什么这个窗口没被收进去」以前只能猜，这里按规则分组列出来。
        var excluded = new List<(IntPtr Handle, string Reason, string Title, string ClassName)>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd)) return true;
            string reason = WindowEnumerator.ExclusionReason(hwnd);
            if (reason == null) return true;   // 候选窗口，上面已经列过
            excluded.Add((hwnd, reason, NativeMethods.Title(hwnd), NativeMethods.ClassName(hwnd)));
            return true;
        }, IntPtr.Zero);

        Console.WriteLine();
        Console.WriteLine($"被排除的可见窗口 {excluded.Count} 个（按规则分组，只列前 6 个）：");
        foreach (var group in excluded.GroupBy(e => e.Reason).OrderByDescending(g => g.Count()))
        {
            Console.WriteLine($"  [{group.Key}] {group.Count()} 个");
            foreach (var item in group.Take(6))
            {
                Console.WriteLine($"    0x{item.Handle.ToInt64():X8}  {item.ClassName,-28}  {Brief(item.Title)}");
            }
            if (group.Count() > 6) Console.WriteLine($"    …还有 {group.Count() - 6} 个");
        }

        return 0;
    }

    private static string Brief(string title)
        => string.IsNullOrEmpty(title) ? "(无标题)" : title.Length <= 40 ? title : title[..40] + "…";
}
