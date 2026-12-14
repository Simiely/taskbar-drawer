using TaskbarDrawer.Core;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 强杀恢复的判定规则：这段逻辑直接操作真实窗口，判错就会误显示用户的窗口。
/// 以前零用例，现在把条件表全部固化成回归。
/// </summary>
public class RecoveryRulesTests
{
    [Fact]
    public void 窗口已不存在时不恢复()
    {
        Assert.False(RecoveryRules.ShouldRecover(
            windowExists: false, recordedProcessId: 100, actualProcessId: 100,
            identityMatches: true, recordedTitle: "记事本", actualTitle: "记事本", visible: false));
    }

    [Fact]
    public void 进程标识不一致时不恢复_句柄被复用()
    {
        Assert.False(RecoveryRules.ShouldRecover(
            windowExists: true, recordedProcessId: 100, actualProcessId: 200,
            identityMatches: true, recordedTitle: "记事本", actualTitle: "记事本", visible: false));
    }

    [Fact]
    public void 记录里没有进程号时跳过进程号比对()
    {
        Assert.True(RecoveryRules.ShouldRecover(
            windowExists: true, recordedProcessId: 0, actualProcessId: 200,
            identityMatches: true, recordedTitle: "记事本", actualTitle: "记事本", visible: false));
    }

    [Fact]
    public void 进程身份不匹配时不恢复_同号不同进程()
    {
        Assert.False(RecoveryRules.ShouldRecover(
            windowExists: true, recordedProcessId: 100, actualProcessId: 100,
            identityMatches: false, recordedTitle: "记事本", actualTitle: "记事本", visible: false));
    }

    [Fact]
    public void 标题变化时不恢复_用户已换内容()
    {
        Assert.False(RecoveryRules.ShouldRecover(
            windowExists: true, recordedProcessId: 100, actualProcessId: 100,
            identityMatches: true, recordedTitle: "未命名", actualTitle: "文档1", visible: false));
    }

    [Fact]
    public void 已经可见时不恢复()
    {
        Assert.False(RecoveryRules.ShouldRecover(
            windowExists: true, recordedProcessId: 100, actualProcessId: 100,
            identityMatches: true, recordedTitle: "记事本", actualTitle: "记事本", visible: true));
    }

    [Fact]
    public void 全部对上时恢复()
    {
        Assert.True(RecoveryRules.ShouldRecover(
            windowExists: true, recordedProcessId: 100, actualProcessId: 100,
            identityMatches: true, recordedTitle: "记事本", actualTitle: "记事本", visible: false));
    }

    [Fact]
    public void 签名与句柄顺序无关()
    {
        Assert.Equal(RecoveryRules.Signature(new long[] { 3, 1, 2 }), RecoveryRules.Signature(new long[] { 1, 2, 3 }));
    }

    [Fact]
    public void 签名能区分不同集合()
    {
        Assert.NotEqual(RecoveryRules.Signature(new long[] { 1, 2 }), RecoveryRules.Signature(new long[] { 1, 2, 3 }));
    }
}
