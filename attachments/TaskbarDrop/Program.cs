using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    private const string MutexName = @"Local\TaskbarDrop.SingleInstance";

    [STAThread]
    private static void Main(string[] args)
    {
        Native.EnablePerMonitorDpi();

        var paths = new AppPaths();
        AppPaths.MigrateLegacy(paths.Root);

        var settings = Settings.Load(paths.SettingsFile);
        var log = new Logger(paths, settings.Logging);

        // 诊断模式放在单实例互斥之前：主程序在跑时也能探测；诊断总是留痕
        if (args.Contains("--probe"))
        {
            log.Enable();
            AppDiagnostics.Probe(log);
            return;
        }

        using var mutex = new Mutex(true, MutexName, out var isFirstInstance);
        if (!isFirstInstance) return;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (_, e) => log.WriteLine("UI 线程异常: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.WriteLine("未处理异常: " + e.ExceptionObject);

        var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.2.2";

        log.WriteLine($"启动 v{version} enabled={settings.Enabled} autostart={settings.AutoStart} logging={settings.Logging}");
        settings.SyncAutoStart(log);

        using var context = new TrayContext(paths, settings, log, version);
        Application.Run(context);
    }
}
