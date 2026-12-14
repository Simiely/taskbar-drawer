using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using TaskbarDrawer.Interop;

namespace TaskbarDrawer.Core;

/// <summary>设置持久化：%LOCALAPPDATA%\TaskbarDrawer\settings.json。</summary>
public sealed class AppSettings
{
    /// <summary>配置版本：v4.1 起只保留一枚热键，旧配置的 Ctrl+Alt+S 会被迁移掉。</summary>
    public int Version { get; set; }

    public bool SingleWindowMode { get; set; }
    public bool AutoStart { get; set; }
    public bool ShowedWelcome { get; set; }

    /// <summary>
    /// 单窗口模式的排除列表：内置资源管理器（不可删除，默认勾选）+ 用户添加的应用。
    /// 列表由 <see cref="WindowExclusion.Normalize"/> 整理，读取端永远拿到至少一项。
    /// </summary>
    public List<WindowExclusion> SingleWindowExclusions { get; set; } = new();

    /// <summary>v5 的旧字段：迁移到排除列表后仍然写回，降级运行时行为不至于突变。</summary>
    public bool ExcludeExplorerFromSingleWindow { get; set; } = true;

    /// <summary>主面板上次关闭时的位置（DIP）。HasPanelPosition 为 false 时按光标所在屏右下角弹出。</summary>
    public bool HasPanelPosition { get; set; }
    public double PanelLeft { get; set; }
    public double PanelTop { get; set; }

    public uint HotkeyModifiers { get; set; } =
        NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT;
    public uint HotkeyVirtualKey { get; set; } = NativeMethods.VK_D;

    /// <summary>场景图标里程序原图标占画布边长的比例（0.55–1.0）。</summary>
    public double SceneAppIconSize { get; set; } = SceneIconMetrics.DefaultAppIconScale;

    /// <summary>场景标识占画布边长的比例（0.25–0.65），叠在原图标左上角或右上角。</summary>
    public double SceneBadgeSize { get; set; } = SceneIconMetrics.DefaultBadgeScale;

    /// <summary>场景标识的 8 色调色板（#RRGGBB）；可在场景编辑里逐个改色，恢复默认即还原这组值。</summary>
    public List<string> SceneBadgeColors { get; set; } = new(SceneBadge.DefaultPalette);

    /// <summary>任务栏系统监控：三项独立开关（默认全关）、刷新间隔（默认 2 秒）。</summary>
    public bool MonitorCpu { get; set; }
    public bool MonitorMemory { get; set; }
    public bool MonitorNetwork { get; set; }
    public int MonitorIntervalSeconds { get; set; } = 2;

    /// <summary>任务栏拖放：把文件拖到任务栏应用图标上松手，用对应应用打开。常驻成本较高，默认关闭，可手动开启。</summary>
    public bool TaskbarDropEnabled { get; set; }

    /// <summary>网速统计的网卡："" = 自动跟随默认路由；否则是 NetworkInterface.Id（GUID）。</summary>
    public string MonitorNetworkInterface { get; set; } = NetworkInterfaceRules.Automatic;

    private const int CurrentVersion = 9;

    /// <summary>当前生效的排除列表：内置资源管理器永远在第一位。</summary>
    public IReadOnlyList<WindowExclusion> Exclusions()
        => WindowExclusion.Normalize(SingleWindowExclusions, ExcludeExplorerFromSingleWindow);

    private static string _folder;
    private static bool _isPortable;
    private static bool _migrationChecked;

    /// <summary>
    /// 数据目录：默认<b>程序所在目录</b>（绿色版，settings / saved-groups / recovery 全在 exe 旁边）。
    /// 可用环境变量 <c>TASKBAR_DRAWER_HOME</c> 覆盖：自动化夹具靠它把配置与场景隔离到临时目录。
    /// 程序目录不可写（例如装在 Program Files）时才回退 <c>%LOCALAPPDATA%\TaskbarDrawer</c>，并记日志。
    /// </summary>
    public static string Folder => _folder ??= ResolveFolder();

    /// <summary>true = 数据目录就在程序目录；false = 用了环境变量覆盖或回退目录。</summary>
    public static bool IsPortable
    {
        get
        {
            _ = Folder; // 先解析目录，否则在首次访问前读到的永远是默认值 false
            return _isPortable;
        }
    }

    private static string ResolveFolder()
    {
        string custom = Environment.GetEnvironmentVariable("TASKBAR_DRAWER_HOME");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            _isPortable = false;
            return custom;
        }

        string baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        if (CanWrite(baseDir))
        {
            _isPortable = true;
            return baseDir;
        }

        _isPortable = false;
        string fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskbarDrawer");
        Diagnostics.Info("app", $"程序目录不可写，数据回退到 {fallback}");
        return fallback;
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write-probe");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 1.18 起数据改放程序目录：首次运行时把旧 %LOCALAPPDATA%\TaskbarDrawer 的配置搬过来，
    /// 全部复制成功后删除旧目录（用户已确认不保留备份）。任何一步失败都保留旧目录并记日志。
    /// </summary>
    private static void MigrateLegacy()
    {
        if (_migrationChecked) return;
        _migrationChecked = true;
        if (!IsPortable) return;

        string legacy = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskbarDrawer");
        if (!Directory.Exists(legacy)) return;
        if (string.Equals(
                Path.GetFullPath(legacy).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            return;

        if (!MigrateFrom(legacy, Folder, out string detail))
        {
            Diagnostics.Info("app", $"迁移未全部成功，保留旧目录 {legacy}");
            return;
        }

        Diagnostics.Info("app", Directory.Exists(legacy)
            ? $"迁移完成，但旧目录删除失败：{legacy}"
            : $"已迁移到 {Folder} 并删除旧目录 {legacy}：{detail}");
    }

    /// <summary>
    /// 把旧目录的 settings / saved-groups / recovery / logs 复制到目标目录：
    /// 目标已有同名文件时保留现有、只补缺失项；全部复制成功后删除旧目录。
    /// 返回 false 表示有文件没复制成功（旧目录必须保留）；detail 是复制清单，供日志记录。
    /// </summary>
    internal static bool MigrateFrom(string legacy, string target, out string detail)
    {
        string[] names = { "settings.json", "saved-groups.json", "recovery.json" };
        bool ok = true;
        var copied = new List<string>();
        try
        {
            Directory.CreateDirectory(target);
        }
        catch (Exception ex)
        {
            Diagnostics.Write("migrate target", ex);
            detail = "";
            return false;
        }
        foreach (string name in names)
        {
            string source = Path.Combine(legacy, name);
            if (!File.Exists(source)) continue;
            string file = Path.Combine(target, name);
            if (File.Exists(file))
            {
                copied.Add(name + "(保留现有)");
                continue;
            }
            try
            {
                File.Copy(source, file);
                copied.Add(name);
            }
            catch (Exception ex)
            {
                ok = false;
                Diagnostics.Write("migrate " + name, ex);
            }
        }

        // 旧日志一并搬走；同名跳过（当天的日志已经写在新位置了）。
        try
        {
            string oldLogs = Path.Combine(legacy, "logs");
            string newLogs = Path.Combine(target, "logs");
            if (Directory.Exists(oldLogs))
            {
                Directory.CreateDirectory(newLogs);
                foreach (string file in Directory.GetFiles(oldLogs))
                {
                    string log = Path.Combine(newLogs, Path.GetFileName(file));
                    if (!File.Exists(log)) File.Copy(file, log);
                }
            }
        }
        catch (Exception ex)
        {
            ok = false;
            Diagnostics.Write("migrate logs", ex);
        }

        detail = string.Join(", ", copied);
        if (!ok) return false;

        try
        {
            Directory.Delete(legacy, true);
        }
        catch (Exception ex)
        {
            Diagnostics.Write("migrate cleanup", ex);
        }
        return true;
    }

    public static string FilePath => Path.Combine(Folder, "settings.json");

    /// <summary>启动时读取配置的告警（损坏 / 为空 / 不可读）；空串表示正常。</summary>
    [JsonIgnore]
    public string LoadWarning { get; private set; } = "";

    /// <summary>保存失败时通知外壳：记日志并提示用户，避免静默回到旧配置。</summary>
    public event Action<string> SaveFailed;

    /// <summary>
    /// 当前生效的调色板：永远返回 8 个合法颜色。缺失 / 非法的槽位退回默认值，
    /// 这样手改配置文件或旧版本没有这个字段时，编辑器里仍然是一组能用的颜色。
    /// </summary>
    public IReadOnlyList<string> BadgePalette()
    {
        var defaults = SceneBadge.DefaultPalette;
        var result = new string[defaults.Count];
        for (int i = 0; i < defaults.Count; i++)
        {
            string stored = SceneBadgeColors != null && i < SceneBadgeColors.Count ? SceneBadgeColors[i] : null;
            result[i] = SceneBadge.TryNormalizeColor(stored, out string normalized) ? normalized : defaults[i];
        }
        return result;
    }

    public static AppSettings Load()
    {
        MigrateLegacy();
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
            if (settings == null)
            {
                Diagnostics.Info("settings", "配置文件内容为空，本次使用默认设置");
                return new AppSettings { LoadWarning = "设置文件内容为空，本次使用默认设置" };
            }

            // 旧版本存的是 Ctrl+Alt+S（用户反馈不生效），v2 起升级到 Ctrl+Alt+Shift+D。
            if (settings.Version < 2)
            {
                settings.HotkeyModifiers =
                    NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT;
                settings.HotkeyVirtualKey = NativeMethods.VK_D;
            }

            // v3 调整了两个尺寸的默认值。旧默认值可能已被启动时的 Save 落盘，
            // 只把恰好等于旧默认值的项换成新默认值，用户手动调过的保持不动。
            if (settings.Version < 3)
            {
                if (Math.Abs(settings.SceneAppIconSize - 0.86) < 0.0001) settings.SceneAppIconSize = 0.80;
                if (Math.Abs(settings.SceneBadgeSize - 0.46) < 0.0001) settings.SceneBadgeSize = 0.60;
            }

            // v4 再次调整默认值（90% / 55%）：同样只替换恰好等于旧默认值的项。
            if (settings.Version < 4)
            {
                if (Math.Abs(settings.SceneAppIconSize - 0.80) < 0.0001)
                    settings.SceneAppIconSize = SceneIconMetrics.DefaultAppIconScale;
                if (Math.Abs(settings.SceneBadgeSize - 0.60) < 0.0001)
                    settings.SceneBadgeSize = SceneIconMetrics.DefaultBadgeScale;
            }

            // v5 新增「资源管理器不计入单窗口模式」，旧配置没有这个字段（反序列化是 false），
            // 按新默认值打开；用户在面板里手动关掉后会随 Version=5 原样保留。
            if (settings.Version < 5) settings.ExcludeExplorerFromSingleWindow = true;

            // v6 把单个开关升级成排除列表：资源管理器的勾选状态从旧字段带过来，
            // 用户之后加的别的应用都写在这里。手改配置漏掉内置项时由 Normalize 补齐。
            if (settings.Version < 6)
                settings.SingleWindowExclusions = new List<WindowExclusion>
                {
                    WindowExclusion.Explorer(settings.ExcludeExplorerFromSingleWindow)
                };
            settings.SingleWindowExclusions =
                WindowExclusion.Normalize(settings.SingleWindowExclusions, settings.ExcludeExplorerFromSingleWindow);
            settings.ExcludeExplorerFromSingleWindow = settings.SingleWindowExclusions[0].Enabled;

            if (settings.Version < CurrentVersion) settings.Version = CurrentVersion;

            // 热键字段非法时回落到默认组合，避免注册一个 VK=0 的假热键。
            if (settings.HotkeyVirtualKey == 0)
            {
                settings.HotkeyModifiers =
                    NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT;
                settings.HotkeyVirtualKey = NativeMethods.VK_D;
            }

            // 图标尺寸只允许各自区间：手改配置文件写出离谱值时退回默认，避免图标画成一团。
            if (settings.SceneAppIconSize < SceneIconMetrics.MinAppIconScale ||
                settings.SceneAppIconSize > SceneIconMetrics.MaxAppIconScale)
                settings.SceneAppIconSize = SceneIconMetrics.DefaultAppIconScale;
            if (settings.SceneBadgeSize < SceneIconMetrics.MinBadgeScale ||
                settings.SceneBadgeSize > SceneIconMetrics.MaxBadgeScale)
                settings.SceneBadgeSize = SceneIconMetrics.DefaultBadgeScale;

            // 调色板补齐成 8 个合法颜色：缺项 / 非法值都落回默认，写回文件时就是干净的。
            settings.SceneBadgeColors = settings.BadgePalette().ToList();

            // 监控刷新间隔只允许 1–10 秒：手改成 0 会变成忙轮询。
            settings.MonitorIntervalSeconds = MonitorIntervalRules.Normalize(settings.MonitorIntervalSeconds);

            // 网卡键只接受空字符串或合法 GUID；手改成乱码时回退自动，避免一直选不中。
            if (!string.IsNullOrWhiteSpace(settings.MonitorNetworkInterface) &&
                !Guid.TryParse(settings.MonitorNetworkInterface, out _))
                settings.MonitorNetworkInterface = NetworkInterfaceRules.Automatic;
            settings.MonitorNetworkInterface ??= NetworkInterfaceRules.Automatic;

            return settings;
        }
        catch (Exception ex)
        {
            // 配置损坏时留一份现场，下一次启动不会再把坏文件当成「用户设置」继续覆盖。
            string corrupt = FilePath + ".corrupt";
            try
            {
                if (File.Exists(FilePath)) File.Copy(FilePath, corrupt, true);
            }
            catch (Exception copyError)
            {
                Diagnostics.Write("settings load backup", copyError);
            }

            Diagnostics.Write("settings load", ex);
            return new AppSettings
            {
                LoadWarning = $"设置文件读取失败，已备份为 {Path.GetFileName(corrupt)}，本次使用默认设置"
            };
        }
    }

    /// <summary>保存耗时的分段日志只在进程内报一次，避免每次改设置都刷一行。</summary>
    private bool _timingLogged;

    private static double ElapsedMs(long from, long to) =>
        (to - from) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    public void Save()
    {        Version = CurrentVersion;
        SingleWindowExclusions =
            WindowExclusion.Normalize(SingleWindowExclusions, ExcludeExplorerFromSingleWindow);
        ExcludeExplorerFromSingleWindow = SingleWindowExclusions[0].Enabled;
        SceneBadgeColors = BadgePalette().ToList();
        try
        {
            Directory.CreateDirectory(Folder);
            string temp = FilePath + ".tmp";
            long serializeStart = System.Diagnostics.Stopwatch.GetTimestamp();
            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            long serializeEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, true);
            long writeEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            // 只报一次：用来分清 105ms 是花在序列化还是写盘，别凭猜优化。
            if (!_timingLogged)
            {
                _timingLogged = true;
                Diagnostics.Info("settings",
                    $"保存耗时 序列化={ElapsedMs(serializeStart, serializeEnd):F1}ms 写盘={ElapsedMs(serializeEnd, writeEnd):F1}ms");
            }
        }
        catch (Exception ex)
        {
            // 写不进去不影响本次运行，但下次启动会回到旧状态：必须留日志并让用户知道。
            Diagnostics.Write("settings save", ex);
            SaveFailed?.Invoke($"设置未能保存：{ex.Message}");
        }
    }
}
