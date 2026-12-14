using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using TaskbarDrawer.Core.Updater;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// UpdateDownloader 的测试：构造已注入 HttpClient，用假的 HttpMessageHandler 覆盖
/// 清单拉取、镜像回退、大小 / sha256 校验、取消这几条分支，不需要联网也不需要真实发布包。
/// </summary>
public class UpdateDownloaderTests
{
    private sealed class FakeHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> respond;

        public FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => this.respond = respond;

        public List<string> RequestedUrls { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            RequestedUrls.Add(request.RequestUri?.ToString() ?? "");
            if (token.IsCancellationRequested) throw new OperationCanceledException(token);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Zip(byte[] payload)
        => new(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };

    /// <summary>内存里打一个只有 TaskbarDrawer.exe 的 zip，避免测试依赖磁盘里的发布包。</summary>
    private static byte[] BuildZip()
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = archive.CreateEntry("TaskbarDrawer.exe").Open();
            byte[] payload = Encoding.UTF8.GetBytes("fake-exe");
            entry.Write(payload, 0, payload.Length);
        }
        return buffer.ToArray();
    }

    private static string Sha256Of(byte[] payload)
        => Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

    private static string ManifestJson(string url, long size, string sha256, params string[] mirrors)
    {
        string mirrorList = string.Join(",", mirrors.Select(mirror => $"\"{mirror}\""));
        return $$"""
        {
          "schema": 2,
          "app": "taskbar-drawer",
          "version": "1.25.9",
          "min_version": "1.23.0",
          "notes": "在线更新",
          "pub_date": "2026-12-14T09:00:00Z",
          "platforms": {
            "windows-x86_64": {
              "url": "{{url}}",
              "size": {{size}},
              "sha256": "{{sha256}}",
              "mirrors": [{{mirrorList}}]
            }
          }
        }
        """;
    }

    private static UpdateDownloader Downloader(FakeHttpHandler handler) => new(new HttpClient(handler));

    private static DirectoryInfo NewTempRoot()
    {
        var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "td-tests-" + Guid.NewGuid().ToString("N")));
        root.Create();
        return root;
    }

    [Fact]
    public async Task 清单拉取成功并解析下载项()
    {
        string json = ManifestJson("https://example.com/app.zip", 1234, "abc", "https://m1/app.zip");
        var handler = new FakeHttpHandler(_ => Json(json));

        ReleaseInfo release = await Downloader(handler).FetchManifestAsync(
            "https://example.com/latest.json", CancellationToken.None);

        Assert.Equal("1.25.9", release.Version);
        Assert.Equal("https://example.com/app.zip", release.Windows.Url);
        Assert.Equal(1234, release.Windows.Size);
        Assert.Equal("abc", release.Windows.Sha256);
        Assert.Single(release.Windows.Mirrors);
    }

    [Fact]
    public async Task 清单请求带时间戳绕开CDN缓存()
    {
        string json = ManifestJson("https://example.com/app.zip", 0, "");
        var handler = new FakeHttpHandler(_ => Json(json));

        await Downloader(handler).FetchManifestAsync("https://example.com/latest.json", CancellationToken.None);

        // 已带查询串时要用 & 追加，不能再补一个 ?
        Assert.StartsWith("https://example.com/latest.json?t=", handler.RequestedUrls[0]);
    }

    [Fact]
    public async Task 清单拉取失败抛出异常()
    {
        var handler = new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await Assert.ThrowsAsync<HttpRequestException>(() => Downloader(handler)
            .FetchManifestAsync("https://example.com/latest.json", CancellationToken.None));
    }

    [Fact]
    public async Task 直链失败后改用镜像并解压()
    {
        byte[] payload = BuildZip();
        string json = ManifestJson("https://primary/app.zip", payload.Length, Sha256Of(payload), "https://mirror/app.zip");
        var handler = new FakeHttpHandler(request =>
            request.RequestUri!.ToString().Contains("primary", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : Zip(payload));

        DirectoryInfo staging = NewTempRoot();
        try
        {
            DirectoryInfo unpacked = await Downloader(handler).DownloadAndStageAsync(
                ReleaseManifest.Parse(json), staging, null, null, CancellationToken.None);

            Assert.True(File.Exists(Path.Combine(unpacked.FullName, "TaskbarDrawer.exe")));
            Assert.False(File.Exists(Path.Combine(staging.FullName, "package.zip")));
        }
        finally
        {
            staging.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task 大小不符时报告所有源失败()
    {
        byte[] payload = BuildZip();
        // 清单里写的大小和实际内容差 10 字节：直链会在下载阶段被拒。
        string json = ManifestJson("https://example.com/app.zip", payload.Length + 10, Sha256Of(payload));
        var handler = new FakeHttpHandler(request => request.RequestUri!.ToString().Contains("latest.json", StringComparison.Ordinal)
            ? Json(json)
            : Zip(payload));

        DirectoryInfo staging = NewTempRoot();
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Downloader(handler)
                .DownloadAndStageAsync(ReleaseManifest.Parse(json), staging, null, null, CancellationToken.None));
            Assert.Contains("所有下载源均失败", error.Message);
        }
        finally
        {
            staging.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task sha256不符时报告所有源失败()
    {
        byte[] payload = BuildZip();
        string json = ManifestJson("https://example.com/app.zip", payload.Length, new string('0', 64));
        var handler = new FakeHttpHandler(request => request.RequestUri!.ToString().Contains("latest.json", StringComparison.Ordinal)
            ? Json(json)
            : Zip(payload));

        DirectoryInfo staging = NewTempRoot();
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Downloader(handler)
                .DownloadAndStageAsync(ReleaseManifest.Parse(json), staging, null, null, CancellationToken.None));
            Assert.Contains("sha256", error.InnerException?.Message ?? "");
        }
        finally
        {
            staging.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task 取消时抛出取消异常()
    {
        byte[] payload = BuildZip();
        string json = ManifestJson("https://example.com/app.zip", payload.Length, Sha256Of(payload));
        var handler = new FakeHttpHandler(_ => Zip(payload));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        DirectoryInfo staging = NewTempRoot();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Downloader(handler)
                .DownloadAndStageAsync(ReleaseManifest.Parse(json), staging, null, null, cts.Token));
        }
        finally
        {
            staging.Delete(recursive: true);
        }
    }
}
