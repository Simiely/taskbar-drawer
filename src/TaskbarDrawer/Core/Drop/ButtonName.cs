#nullable enable
using System.Text;

namespace TaskbarDrawer.Core.Drop;

/// <summary>任务栏按钮名称的清洗与匹配评分，纯规则、无副作用。</summary>
internal static class ButtonName
{
    /// <summary>去掉「- 1 个运行窗口」「- 已固定」等状态后缀。</summary>
    public static string Clean(string raw)
    {
        var name = raw.Trim();
        foreach (var separator in new[] { " - ", " – " })
        {
            var index = name.LastIndexOf(separator, StringComparison.Ordinal);
            if (index <= 0) continue;
            if (!IsStateSuffix(name[(index + separator.Length)..].Trim())) continue;
            name = name[..index].Trim();
            break;
        }
        return name;
    }

    private static bool IsStateSuffix(string tail) =>
        tail.Contains("运行窗口", StringComparison.Ordinal)
        || tail.Contains("running window", StringComparison.OrdinalIgnoreCase)
        || tail.Contains("已固定", StringComparison.Ordinal)
        || tail.Contains("pinned", StringComparison.OrdinalIgnoreCase);

    /// <summary>任务栏外壳按钮的固定名称，这些按钮没有对应应用，不能做名称兜底。</summary>
    public static bool IsShellLabel(string name)
    {
        var normalized = Normalize(name);
        return normalized is "开始" or "start" or "搜索" or "search"
            or "任务视图" or "taskview" or "显示桌面" or "showdesktop";
    }

    /// <summary>名称匹配分：完全相同 1000，包含关系 200~600，无关 0。</summary>
    public static int Score(string wanted, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return 0;
        var a = Normalize(wanted);
        var b = Normalize(candidate);
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1000;
        if (b.Contains(a, StringComparison.Ordinal)) return 400 + Math.Min(200, a.Length * 10);
        if (a.Contains(b, StringComparison.Ordinal)) return 200 + Math.Min(200, b.Length * 10);
        return 0;
    }

    /// <summary>只保留字母与数字并转小写，消除空格、标点与全半角差异。</summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) builder.Append(ch);
        }
        return builder.ToString();
    }
}