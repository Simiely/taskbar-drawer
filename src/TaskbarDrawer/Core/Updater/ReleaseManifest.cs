#nullable enable
using System.Text.Json;

namespace TaskbarDrawer.Core.Updater;

/// <summary>
/// app-releases 的 schema 2 清单里，一个平台条目的下载信息。
/// url 是直链，mirrors 只是国内加速的备用源。
/// </summary>
public sealed record ReleaseAsset(
    string Url,
    long Size,
    string Sha256,
    IReadOnlyList<string> Mirrors);

/// <summary>一次可更新的发布信息，只保留客户端真正用得到的字段。</summary>
public sealed record ReleaseInfo(
    string App,
    string Version,
    string MinVersion,
    string Notes,
    string PublishedAt,
    ReleaseAsset Windows);

/// <summary>
/// 纯数字版本比较：1.9 &lt; 1.10，缺段按 0，忽略 v 前缀和 +build / -preview 后缀。
/// 与发布端的语义保持一致，不引入 NuGet 版本依赖。
/// </summary>
public static class VersionOrder
{
    public static bool IsNewer(string candidate, string current)
    {
        var a = Segments(candidate);
        var b = Segments(current);
        if (a.Count == 0 || b.Count == 0) return false;

        int length = Math.Max(a.Count, b.Count);
        for (int i = 0; i < length; i++)
        {
            int left = i < a.Count ? a[i] : 0;
            int right = i < b.Count ? b[i] : 0;
            if (left != right) return left > right;
        }
        return false;
    }

    private static List<int> Segments(string text)
    {
        var result = new List<int>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        string head = text.Trim().TrimStart('v', 'V');
        int cut = head.IndexOfAny(new[] { '+', '-' });
        if (cut >= 0) head = head[..cut];

        foreach (string piece in head.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(piece, out int number)) return new List<int>();
            result.Add(number);
        }
        return result;
    }
}

/// <summary>
/// 解析 latest.json。按 schema 2 读取 platforms.windows-x86_64，
/// 找不到时退回 assets 数组第一个带 url 的条目，兼容早期清单。
/// </summary>
public static class ReleaseManifest
{
    private const string WindowsKey = "windows-x86_64";

    public static ReleaseInfo Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new FormatException("清单内容为空");

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string version = ReadString(root, "version").Trim();
        if (version.Length == 0)
            throw new FormatException("清单缺少 version 字段");

        var asset = ReadPlatform(root) ?? ReadFirstAsset(root);
        if (asset == null || asset.Url.Length == 0)
            throw new FormatException("清单缺少可用的 Windows 下载项");

        return new ReleaseInfo(
            ReadString(root, "app"),
            version,
            ReadString(root, "min_version"),
            ReadString(root, "notes"),
            ReadString(root, "pub_date"),
            asset);
    }

    private static ReleaseAsset? ReadPlatform(JsonElement root)
    {
        if (!root.TryGetProperty("platforms", out var platforms) ||
            platforms.ValueKind != JsonValueKind.Object ||
            !platforms.TryGetProperty(WindowsKey, out var entry) ||
            entry.ValueKind != JsonValueKind.Object)
            return null;

        return ReadAsset(entry);
    }

    private static ReleaseAsset? ReadFirstAsset(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var element in assets.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                var asset = ReadAsset(element);
                if (asset != null && asset.Url.Length > 0) return asset;
            }
        }
        return null;
    }

    private static ReleaseAsset? ReadAsset(JsonElement element)
    {
        string url = ReadString(element, "url").Trim();
        if (url.Length == 0) return null;

        var mirrors = new List<string>();
        if (element.TryGetProperty("mirrors", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                string mirror = item.ValueKind == JsonValueKind.String ? item.GetString() ?? "" : "";
                if (mirror.Trim().Length > 0) mirrors.Add(mirror.Trim());
            }
        }

        return new ReleaseAsset(url, ReadInt64(element, "size"), ReadString(element, "sha256"), mirrors);
    }

    private static string ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static long ReadInt64(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.TryGetInt64(out long number) ? number : 0;
}
