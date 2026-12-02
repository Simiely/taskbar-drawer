#nullable enable
using System.IO;

namespace TaskbarDrawer.Core.Drop;

/// <summary>在任务栏固定快捷方式里按名称找目标，取分数最高者，避免首个及格项误匹配。</summary>
internal sealed class ShortcutResolver
{
    private const int MinimumScore = 300;

    private readonly DropLog log;

    public ShortcutResolver(DropLog log) => this.log = log;

    public LaunchTarget? Resolve(string buttonName)
    {
        LaunchTarget? best = null;
        var bestScore = 0;
        var bestLabel = "";

        foreach (var lnk in PinnedShortcuts())
        {
            var display = Path.GetFileNameWithoutExtension(lnk);
            var score = ButtonName.Score(buttonName, display);
            if (score < MinimumScore || score <= bestScore) continue;

            var target = ReadShortcut(lnk);
            if (target == null) continue;

            best = target;
            bestScore = score;
            bestLabel = display;
        }

        if (best != null) log.WriteLine($"固定快捷方式匹配 '{bestLabel}' score={bestScore} -> {best}");
        return best;
    }

    private static IEnumerable<string> PinnedShortcuts()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        if (!Directory.Exists(folder)) yield break;
        foreach (var file in Directory.EnumerateFiles(folder, "*.lnk")) yield return file;
    }

    private static LaunchTarget? ReadShortcut(string lnkPath)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            string target = (string)shortcut.TargetPath;
            if (string.IsNullOrWhiteSpace(target)) return null;
            string arguments = (string)shortcut.Arguments;
            return LaunchTarget.Exe(target, string.IsNullOrWhiteSpace(arguments) ? null : arguments);
        }
        catch
        {
            return null;
        }
    }
}