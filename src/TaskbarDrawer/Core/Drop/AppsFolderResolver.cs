#nullable enable
using System.IO;

namespace TaskbarDrawer.Core.Drop;

/// <summary>
/// 从 shell:AppsFolder 按显示名找应用标识，补上 MSAA 任务栏按钮没有 AutomationId 的缺口。
/// 命中打包应用时返回 AUMID，后续仍由执行别名启动（不引入 WinRT）。
/// </summary>
internal sealed class AppsFolderResolver
{
    private const int MinimumScore = 400;
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);

    private readonly DropLog log;
    private readonly object gate = new();
    private (List<(string Name, string Path)> Items, DateTime At)? cache;

    public AppsFolderResolver(DropLog log) => this.log = log;

    public LaunchTarget? Resolve(string buttonName)
    {
        LaunchTarget? best = null;
        var bestScore = 0;
        var bestLabel = "";

        foreach (var (name, path) in Load())
        {
            var score = ButtonName.Score(buttonName, name);
            if (score < MinimumScore || score <= bestScore) continue;

            var target = ToTarget(path);
            if (target == null) continue;

            best = target;
            bestScore = score;
            bestLabel = name;
        }

        if (best != null) log.WriteLine($"应用列表匹配 '{bestLabel}' score={bestScore} -> {best}");
        return best;
    }

    private List<(string Name, string Path)> Load()
    {
        lock (gate)
        {
            if (cache is { } cached && DateTime.UtcNow - cached.At < Ttl) return cached.Items;
        }

        var items = new List<(string, string)>();
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type != null)
            {
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                dynamic folderItems = folder.Items();
                var count = (int)folderItems.Count;

                for (var i = 0; i < count; i++)
                {
                    try
                    {
                        dynamic item = folderItems.Item(i);
                        var name = item.Name?.ToString() ?? "";
                        var path = item.Path?.ToString() ?? "";
                        if (name.Length > 0 && path.Length > 0) items.Add((name, path));
                    }
                    catch
                    {
                        // 个别条目读不到就跳过
                    }
                }
            }
        }
        catch (Exception ex)
        {
            log.WriteLine("应用列表枚举失败: " + ex.Message);
        }

        lock (gate) cache = (items, DateTime.UtcNow);
        return items;
    }

    private static LaunchTarget? ToTarget(string path)
    {
        if (path.Contains('!') && !path.Contains('\\')) return LaunchTarget.Aumid(path);
        if (File.Exists(path)) return LaunchTarget.Exe(path);
        return null;
    }
}
