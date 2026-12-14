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
    private bool _applied;

    public UpdateCoordinator(string currentVersion, HttpClient? http = null)
    {
        _currentVersion = currentVersion ?? "";
        // 更新包可能较大：保留系统代理（国内更稳），放宽总超时到 5 分钟。
        _downloader = new UpdateDownloader(http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) });
    }

    public UpdateStage Stage => _staged == null ? UpdateStage.Idle : UpdateStage.Staged;

    /// <summary>已暂存的版本号；null = 还没有可安装的新版本。</summary>
    public string? StagedVersion => _staged?.Version;

    /// <summary>
    /// 检查清单并在有新版时下载解压到 staging。<b>不</b>负责应用——
    /// 应用必须由调用方在「界面上已经告诉用户」之后单独调用 <see cref="Apply"/>，
    /// 否则窗口还没来得及显示就重启了。
    /// </summary>
    public async Task CheckAndDownloadAsync(
        IProgress<string>? progress,
        IProgress<DownloadProgress>? transfer,
        CancellationToken token = default)
    {
        if (_applied) return;
        if (_staged != null && _stagedFiles != null) return;   // 已经下载过，别重复下

        var release = await _downloader.FetchManifestAsync(ManifestUrl, token);
        if (!VersionOrder.IsNewer(release.Version, _currentVersion))
        {
            progress?.Report($"已是最新版本 {_currentVersion}");
            return;
        }

        progress?.Report($"发现 {release.Version}，开始下载");
        _stagedFiles = await _downloader.DownloadAndStageAsync(
            release, UpdateApplicator.StagingDirectory(), progress, transfer, token);
        _staged = release;
        progress?.Report($"{release.Version} 已下载完成");
    }

    /// <summary>
    /// 应用已下载的更新：写替换脚本并启动它。
    /// <b>幂等</b>——这个方法每被多调一次就会多起一个 PowerShell，
    /// 两个脚本会同时往安装目录复制，后一个撞上「文件正被使用」然后回滚，把刚起来的新实例一起搞死
    /// （1.25.1 更新时真实踩到过）。所以第一次之后一律拒绝。
    /// </summary>
    public string Apply()
    {
        if (_applied) return "正在更新，请稍候…";
        if (_stagedFiles == null || _staged == null) return "没有已下载的更新";

        _applied = true;
        var script = UpdateApplicator.WriteApplyScript(_stagedFiles, _staged);
        UpdateApplicator.Launch(script);
        return $"正在安装 {_staged.Version}，程序即将重启…";
    }
}
