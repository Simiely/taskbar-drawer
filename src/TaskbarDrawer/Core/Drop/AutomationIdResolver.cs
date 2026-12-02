#nullable enable
using System.IO;

namespace TaskbarDrawer.Core.Drop;

/// <summary>
/// 解析 Win11 任务栏按钮的 AutomationId：
///   Appid: {KNOWN_FOLDER_GUID}\path\app.exe 或 Appid: D:\path\app.exe -> 直接启动 exe
///   Appid: PackageFamilyName!AppId -> 打包应用，交给执行别名启动
/// </summary>
internal sealed class AutomationIdResolver
{
    private const string Prefix = "Appid:";

    private readonly DropLog log;

    public AutomationIdResolver(DropLog log) => this.log = log;

    /// <summary>Appid: 前缀代表应用标识；StartButton / NotifyItemIcon 等外壳标识返回 false。</summary>
    public static bool IsAppId(string? automationId) =>
        !string.IsNullOrWhiteSpace(automationId)
        && automationId.TrimStart().StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public LaunchTarget? Resolve(string? automationId)
    {
        if (string.IsNullOrWhiteSpace(automationId)) return null;

        var raw = automationId.Trim();
        if (!raw.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            log.WriteLine($"未识别的 AutomationId: {raw}");
            return null;
        }

        raw = raw[Prefix.Length..].Trim();
        if (raw.Length == 0) return null;

        if (raw.Contains('!') && !raw.Contains('\\'))
        {
            log.WriteLine($"AutomationId 命中 UWP: {raw}");
            return LaunchTarget.Aumid(raw);
        }

        var path = ExpandKnownFolder(raw);
        if (path == null)
        {
            log.WriteLine($"AutomationId 无法解析: {raw}");
            return null;
        }

        if (File.Exists(path))
        {
            log.WriteLine($"AutomationId 命中 exe: {path}");
            return LaunchTarget.Exe(path);
        }

        // 显式 AUMID（如 com.electron.Feishu）既不是路径也不是可激活标识，交给后续回退
        log.WriteLine($"AutomationId 未给出可用 exe: {path}");
        return null;
    }

    /// <summary>Appid 可能是 {6D809377-...}\Adobe\... 形式，GUID 为 KnownFolderId。</summary>
    private static string? ExpandKnownFolder(string raw)
    {
        if (!raw.StartsWith('{')) return raw;

        var close = raw.IndexOf('}');
        if (close <= 0) return null;
        if (!Guid.TryParse(raw[..(close + 1)], out var id)) return null;

        var folder = Native.GetKnownFolderPath(id);
        if (string.IsNullOrEmpty(folder)) return null;

        var rest = raw[(close + 1)..].TrimStart('\\');
        return rest.Length == 0 ? folder : Path.Combine(folder, rest);
    }
}