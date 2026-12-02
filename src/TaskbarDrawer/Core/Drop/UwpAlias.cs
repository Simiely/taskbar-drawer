#nullable enable
using System.IO;

namespace TaskbarDrawer.Core.Drop;

/// <summary>
/// 打包应用（UWP）支持：在 WindowsApps 里按 AUMID 找执行别名。
/// 只依赖执行别名，不引入 WinRT 投影（省 23.7MB 体积）；没有别名的应用（如照片）不支持拖放。
/// </summary>
internal sealed class UwpAlias
{
    private readonly DropLog log;
    private readonly Dictionary<string, string?> aliases = new();
    private readonly object gate = new();

    public UwpAlias(DropLog log) => this.log = log;

    public string? Find(string aumid)
    {
        lock (gate)
        {
            if (aliases.TryGetValue(aumid, out var cached)) return cached;
        }

        string? found = null;
        try
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Microsoft\WindowsApps");
            if (Directory.Exists(folder))
            {
                foreach (var exe in Directory.EnumerateFiles(folder, "*.exe"))
                {
                    var data = Native.ReadReparsePointText(exe);
                    if (data != null && data.Contains(aumid, StringComparison.OrdinalIgnoreCase))
                    {
                        found = exe;
                        break;
                    }
                }
            }
        }
        catch
        {
        }

        lock (gate) aliases[aumid] = found;
        log.WriteLine(found != null ? $"UWP 执行别名: {aumid} -> {found}" : $"UWP 无执行别名: {aumid}");
        return found;
    }
}