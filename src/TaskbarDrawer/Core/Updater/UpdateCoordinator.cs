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
    private ReleaseInfo? _available;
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

    /// <summary>清单里发现的新版本号；null = 已是最新（或还没检查）。</summary>
    public string? AvailableVersion => _available?.Version;

    /// <summary>已暂存的版本号；null = 还没有可安装的新版本。</summary>
    public string? StagedVersion => _staged?.Version;

    /// <summary>
    /// 只做「拉清单 + 比版本」，返回有新版时的版本号，否则 null。
    /// 单独一步是为了让界面先决定要不要弹窗：已经是最新时不该闪一个窗口出来又关掉。
    /// </summary>
    public async Task<string?> CheckAsync(CancellationToken token = default)
    {
        if (_applied) return null;
        if (_available != null) return _available.Version;
        if (_staged != null) return _staged.Version;

        var release = await _downloader.FetchManifestAsync(ManifestUrl, token);
        if (!VersionOrder.IsNewer(release.Version, _currentVersion)) return null;

        _available = release;
        return release.Version;
    }

    /// <summary>下载 <see cref="CheckAsync"/> 发现的版本并解压到 staging，进度经 transfer 上报。</summary>
    public async Task DownloadAsync(
        IProgress<string>? progress,
        IProgress<DownloadProgress>? transfer,
        CancellationToken token = default)
    {
        if (_available == null || _staged != null) return;

        progress?.Report($"正在下载 {_available.Version}");
        _stagedFiles = await _downloader.DownloadAndStageAsync(
            _available, UpdateApplicator.StagingDirectory(), progress, transfer, token);
        _staged = _available;
        progress?.Report($"{_staged.Version} 下载完成");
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
