using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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

    [Fact]
    public void 没有暂存时应用直接被拒()
        => Assert.Equal("没有已下载的更新", new UpdateCoordinator("1.25.1").Apply());

    /// <summary>清单只喂一个固定响应，专门验证「要不要弹窗」的判断。</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly string _json;
        public StubHandler(string json) => _json = json;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_json, Encoding.UTF8, "application/json")
            });
    }

    private static UpdateCoordinator CoordinatorFor(string current)
        => new(current, new HttpClient(new StubHandler(SampleManifest)));

    [Fact]
    public async Task 有新版本时返回版本号()
        => Assert.Equal("1.25.0", await CoordinatorFor("1.24.9").CheckAsync());

    [Fact]
    public async Task 已是最新时不返回版本_界面因此不弹窗()
    {
        var coordinator = CoordinatorFor("1.25.4");
        Assert.Null(await coordinator.CheckAsync());
        Assert.Null(coordinator.AvailableVersion);
        Assert.Null(coordinator.StagedVersion);
        Assert.Equal(UpdateStage.Idle, coordinator.Stage);
    }

    [Fact]
    public async Task 版本相同时也不弹窗()
        => Assert.Null(await CoordinatorFor("1.25.0").CheckAsync());

    /// <summary>
    /// 替换脚本必须自带三条硬约束——1.25.1 更新时踩到的坑：
    /// 两份脚本并发复制 → 后一份撞锁 → 回滚把刚启动的新实例搞死，程序没起来。
    /// </summary>
    [Fact]
    public void 替换脚本带互斥_版本自证_启动后不回滚()
    {
        string script = UpdateApplicator.BuildScript(
            @"C:\app", @"C:\app\update\staging\files", @"C:\app\update\update.log", 4321, "1.25.2", 1234, "abc");

        Assert.Contains("Local\\TaskbarDrawer.UpdateApply", script);   // 单实例互斥
        Assert.Contains("$expectSize = 1234", script);                 // 复制后大小自证
        Assert.Contains("$expectSha = 'abc'", script);                 // 复制后 sha256 自证
        Assert.Contains("apply failed after launch", script);          // 启动后不再回滚覆盖
        Assert.Contains("launch exited early", script);                // 启动失败要记退出码
        Assert.Contains("fallback launch via explorer", script);       // 三次失败后的兜底
        Assert.Contains("$oldPid = 4321", script);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(336131, "328 KB")]
    [InlineData(1024 * 1024 * 3 / 2, "1.5 MB")]
    public void 进度文案单位(long bytes, string expected)
        => Assert.Equal(expected, TaskbarDrawer.UI.UpdateWindow.Describe(bytes));
}
