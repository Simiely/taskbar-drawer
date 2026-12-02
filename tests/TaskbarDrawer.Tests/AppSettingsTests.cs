using System.IO;
using TaskbarDrawer.Core;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>调色板与默认尺寸：非法 / 缺失的色块都补齐成默认值，读取时不会得到半截调色板。</summary>
public class AppSettingsTests
{
    [Fact]
    public void 默认尺寸是90和55()
    {
        var settings = new AppSettings();
        Assert.Equal(0.90, settings.SceneAppIconSize);
        Assert.Equal(0.55, settings.SceneBadgeSize);
    }

    [Fact]
    public void 默认在程序目录_没有环境变量覆盖时()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TASKBAR_DRAWER_HOME"))) return;

        Assert.True(AppSettings.IsPortable);
        Assert.Equal(
            AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
            AppSettings.Folder.TrimEnd(Path.DirectorySeparatorChar));
    }

    [Fact]
    public void 迁移_复制配置与日志后删除旧目录()
    {
        string root = TempDir();
        string legacy = Path.Combine(root, "legacy");
        string target = Path.Combine(root, "target");
        Directory.CreateDirectory(Path.Combine(legacy, "logs"));
        File.WriteAllText(Path.Combine(legacy, "settings.json"), "{\"Version\":7}");
        File.WriteAllText(Path.Combine(legacy, "saved-groups.json"), "[]");
        File.WriteAllText(Path.Combine(legacy, "logs", "app-20261201.log"), "old");
        try
        {
            Assert.True(AppSettings.MigrateFrom(legacy, target, out string detail));

            Assert.Equal("{\"Version\":7}", File.ReadAllText(Path.Combine(target, "settings.json")));
            Assert.True(File.Exists(Path.Combine(target, "saved-groups.json")));
            Assert.True(File.Exists(Path.Combine(target, "logs", "app-20261201.log")));
            Assert.Contains("settings.json", detail);
            Assert.False(Directory.Exists(legacy));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void 迁移_不覆盖目标已有配置()
    {
        string root = TempDir();
        string legacy = Path.Combine(root, "legacy");
        string target = Path.Combine(root, "target");
        Directory.CreateDirectory(legacy);
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(legacy, "settings.json"), "旧配置");
        File.WriteAllText(Path.Combine(target, "settings.json"), "现有配置");
        try
        {
            Assert.True(AppSettings.MigrateFrom(legacy, target, out string detail));

            Assert.Equal("现有配置", File.ReadAllText(Path.Combine(target, "settings.json")));
            Assert.Contains("保留现有", detail);
            Assert.False(Directory.Exists(legacy));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static string TempDir()
        => Path.Combine(Path.GetTempPath(), "taskbar-drawer-tests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void BadgePalette_没有自定义时就是默认八色()
    {
        var palette = new AppSettings().BadgePalette();
        Assert.Equal(SceneBadge.DefaultPalette, palette);
        Assert.Equal("#000000", palette[7]);
    }

    [Fact]
    public void BadgePalette_自定义颜色原样保留_缺项与非法值补默认()
    {
        var settings = new AppSettings
        {
            SceneBadgeColors = new List<string> { "#abcdef", "red", "", "#12345" }
        };

        var palette = settings.BadgePalette();
        Assert.Equal(8, palette.Count);
        Assert.Equal("#ABCDEF", palette[0]);
        Assert.Equal(SceneBadge.DefaultPalette[1], palette[1]);
        Assert.Equal(SceneBadge.DefaultPalette[2], palette[2]);
        Assert.Equal(SceneBadge.DefaultPalette[3], palette[3]);
        Assert.Equal(SceneBadge.DefaultPalette[7], palette[7]);
    }

    [Fact]
    public void 排除列表默认只有内置资源管理器_默认勾选()
    {
        var rules = new AppSettings().Exclusions();
        Assert.Single(rules);
        Assert.True(rules[0].BuiltIn);
        Assert.True(rules[0].Enabled);
    }

    [Fact]
    public void 旧开关关掉时迁移后资源管理器也是关的()
    {
        var settings = new AppSettings { ExcludeExplorerFromSingleWindow = false };
        var rules = settings.Exclusions();

        Assert.Single(rules);
        Assert.False(rules[0].Enabled);
    }
}
