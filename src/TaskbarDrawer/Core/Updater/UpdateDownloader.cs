#nullable enable
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace TaskbarDrawer.Core.Updater;

/// <summary>传输进度：已接收字节 / 总字节。<c>Total</c> 为 0 表示服务器没给 Content-Length。</summary>
public readonly record struct DownloadProgress(long Received, long Total);

/// <summary>
/// 下载一个发布资产到 staging：先直链、失败逐个试镜像；
/// 下载完核对大小与 sha256，最后解压到 staging 目录。
/// </summary>
public sealed class UpdateDownloader
{
    private readonly HttpClient _http;

    public UpdateDownloader(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    /// <summary>拉取清单；加时间戳参数绕开 CDN 缓存。</summary>
    public async Task<ReleaseInfo> FetchManifestAsync(string url, CancellationToken token)
    {
        string buster = url.Contains('?') ? "&" : "?";
        using var response = await _http.GetAsync(
            url + buster + "t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(token);
        return ReleaseManifest.Parse(json);
    }

    public async Task<DirectoryInfo> DownloadAndStageAsync(
        ReleaseInfo release,
        DirectoryInfo stagingRoot,
        IProgress<string>? progress,
        IProgress<DownloadProgress>? transfer,
        CancellationToken token)
    {
        var urls = new List<string> { release.Windows.Url };
        urls.AddRange(release.Windows.Mirrors);

        string archive = Path.Combine(stagingRoot.FullName, "package.zip");
        Directory.CreateDirectory(stagingRoot.FullName);
        Exception? lastError = null;

        foreach (string url in urls)
        {
            try
            {
                progress?.Report("下载更新包…");
                await DownloadToFileAsync(url, archive, release.Windows.Size, progress, transfer, token);
                Verify(archive, release.Windows);
                break;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                progress?.Report("下载失败，尝试备用源…");
                if (File.Exists(archive)) File.Delete(archive);
            }
        }

        if (lastError != null && !File.Exists(archive))
            throw new InvalidOperationException("所有下载源均失败", lastError);

        progress?.Report("解压更新包…");
        string unpacked = Path.Combine(stagingRoot.FullName, "files");
        if (Directory.Exists(unpacked)) Directory.Delete(unpacked, recursive: true);
        ZipFile.ExtractToDirectory(archive, unpacked);
        File.Delete(archive);
        return new DirectoryInfo(unpacked);
    }

    private async Task DownloadToFileAsync(
        string url,
        string target,
        long expectedSize,
        IProgress<string>? progress,
        IProgress<DownloadProgress>? transfer,
        CancellationToken token)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();

        long? declared = response.Content.Headers.ContentLength;
        if (expectedSize > 0 && declared.HasValue && declared.Value != expectedSize)
            throw new IOException($"下载大小不符：期望 {expectedSize}，实际 {declared}");

        await using var source = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 256 * 1024, true);

        long totalLength = declared ?? expectedSize;
        var buffer = new byte[256 * 1024];
        long total = 0;
        while (true)
        {
            int read = await source.ReadAsync(buffer, token);
            if (read == 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), token);
            total += read;
            // 每读一块就报一次：包本身不大（几百 KB），按百分比节流反而看不到进度。
            transfer?.Report(new DownloadProgress(total, totalLength));
        }

        transfer?.Report(new DownloadProgress(total, totalLength > 0 ? totalLength : total));
        progress?.Report("下载完成，校验中…");

        if (expectedSize > 0 && total != expectedSize)
            throw new IOException($"下载不完整：期望 {expectedSize}，实际 {total}");
    }

    private static void Verify(string archive, ReleaseAsset asset)
    {
        var info = new FileInfo(archive);
        if (asset.Size > 0 && info.Length != asset.Size)
            throw new IOException($"文件大小校验失败：期望 {asset.Size}，实际 {info.Length}");

        if (!string.IsNullOrWhiteSpace(asset.Sha256))
        {
            string actual = Sha256(archive);
            if (!string.Equals(actual, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("更新包 sha256 校验失败");
        }
    }

    private static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
