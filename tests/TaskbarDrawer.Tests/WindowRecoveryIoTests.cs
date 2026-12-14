using System.IO;
using TaskbarDrawer.Core;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 恢复记录落盘的 I/O 路径：以前用真实用户目录，测试会污染用户文件，所以零覆盖。
/// 现在目录可注入，只测「无文件 / 坏文件 / 空集合」这三条分支，不碰窗口。
/// </summary>
public class WindowRecoveryIoTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tdr-recovery-" + Guid.NewGuid().ToString("N"));

    public WindowRecoveryIoTests()
    {
        Directory.CreateDirectory(_dir);
        WindowRecovery.OverrideFolder(_dir);
    }

    private string FilePath => Path.Combine(_dir, "recovery.json");

    public void Dispose()
    {
        WindowRecovery.OverrideFolder(null);
        try { Directory.Delete(_dir, recursive: true); } catch { /* 清理失败不影响结论 */ }
    }

    [Fact]
    public void 没有恢复文件时返回零()
    {
        Assert.Equal(0, WindowRecovery.Recover());
    }

    [Fact]
    public void 空集合保存会把旧文件删掉()
    {
        File.WriteAllText(FilePath, "[]");

        WindowRecovery.Save(Array.Empty<StashedWindow>());

        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void 损坏的恢复文件按没有记录处理并清掉()
    {
        File.WriteAllText(FilePath, "{ 这不是 JSON");

        int recovered = WindowRecovery.Recover();

        Assert.Equal(0, recovered);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void 空数组文件不会抛异常()
    {
        File.WriteAllText(FilePath, "[]");

        Assert.Equal(0, WindowRecovery.Recover());
        Assert.False(File.Exists(FilePath));
    }
}
