#nullable enable
using System.IO;
using System.Net.Http;

namespace TaskbarDrawer.Core.Updater;

/// <summary>更新流程的三种状态：空闲 → 已暂存待应用。</summary>
public enum UpdateStage
{
    Idle,
    Staged
}

/// <summary>
/// 编排「检查 → 下载 → 应用」。UI 只需调用 Advance()：
/// 空闲时检查并下载，已暂存时应用。状态与结果都回传给 UI 显示。
/// </summary>
public sealed class UpdateCoordinator
{
    public const string ManifestUrl =
        "https://github.com/Simiely/app-releases/releases/download/taskbar-drawer-latest/latest.json";

    private readonly UpdateDownloader _downloader;
    private readonly string _currentVersion;
    private ReleaseInfo? _staged;
    private DirectoryInfo? _stagedFiles;

    public UpdateCoordinator(string currentVersion, HttpClient? http = null)
    {
        _currentVersion = currentVersion ?? "";
        // 更新包可能较大：保留系统代理（国内更稳），放宽总超时到 5 分钟。
        _downloader = new UpdateDownloader(http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) });
    }

    public UpdateStage Stage => _staged == null ? UpdateStage.Idle : UpdateStage.Staged;

    /// <summary>
    /// 前进一步。返回给用户看的状态文案。
    /// 空闲：检查版本，有新版则下载暂存；已暂存：写脚本并启动替换。
    /// </summary>
    public async Task<string> AdvanceAsync(IProgress<string>? progress, CancellationToken token = default)
    {
        if (_staged != null && _stagedFiles != null)
            return Apply();

        var release = await _downloader.FetchManifestAsync(ManifestUrl, token);
        if (!VersionOrder.IsNewer(release.Version, _currentVersion))
            return "已是最新版本";

        progress?.Report($"发现 {release.Version}，下载中…");
        _stagedFiles = await _downloader.DownloadAndStageAsync(
            release, UpdateApplicator.StagingDirectory(), progress, token);
        _staged = release;
        return $"{release.Version} 已就绪，再次点击应用";
    }

    private string Apply()
    {
        var script = UpdateApplicator.WriteApplyScript(_stagedFiles!, _staged!.Version);
        UpdateApplicator.Launch(script);
        return "正在更新，即将重启…";
    }
}
