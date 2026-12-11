using TaskbarDrawer.Core.Updater;
using Xunit;

namespace TaskbarDrawer.Tests;

public class UpdaterTests
{
    [Theory]
    [InlineData("1.25.0", "1.23.6", true)]
    [InlineData("1.9.0", "1.10.0", false)]
    [InlineData("1.23.6", "1.23.6", false)]
    [InlineData("v1.24.0", "1.23.6", true)]
    [InlineData("1.25.0+build", "1.24.9", true)]
    [InlineData("1.25.0-preview", "1.25.0", false)]
    [InlineData("", "1.0.0", false)]
    public void 版本比较按数字段(string candidate, string current, bool expected)
        => Assert.Equal(expected, VersionOrder.IsNewer(candidate, current));

    private const string SampleManifest = """
    {
      "schema": 2,
      "app": "taskbar-drawer",
      "version": "1.25.0",
      "min_version": "1.23.0",
      "notes": "在线更新",
      "pub_date": "2026-12-11T09:00:00Z",
      "platforms": {
        "windows-x86_64": {
          "url": "https://example.com/app.zip",
          "size": 1234,
          "sha256": "abc",
          "mirrors": ["https://mirror1/app.zip", "https://mirror2/app.zip"]
        }
      }
    }
    """;

    [Fact]
    public void 清单解析读取windows资产()
    {
        var info = ReleaseManifest.Parse(SampleManifest);
        Assert.Equal("1.25.0", info.Version);
        Assert.Equal("1.23.0", info.MinVersion);
        Assert.Equal("https://example.com/app.zip", info.Windows.Url);
        Assert.Equal(1234, info.Windows.Size);
        Assert.Equal(2, info.Windows.Mirrors.Count);
    }

    [Fact]
    public void 清单缺少版本抛出格式错误()
        => Assert.Throws<FormatException>(() => ReleaseManifest.Parse("{\"app\":\"taskbar-drawer\"}"));

    [Fact]
    public void 清单无windows项时回退到assets()
    {
        const string json = """
        {"version":"1.25.0","assets":[{"url":"https://example.com/fallback.zip","size":9,"sha256":"x"}]}
        """;
        var info = ReleaseManifest.Parse(json);
        Assert.Equal("https://example.com/fallback.zip", info.Windows.Url);
        Assert.Empty(info.Windows.Mirrors);
    }

    [Fact]
    public void 无下载项的清单抛出格式错误()
        => Assert.Throws<FormatException>(() => ReleaseManifest.Parse("{\"version\":\"1.25.0\"}"));
}
