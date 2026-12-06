using TaskbarDrawer.Core;
using TaskbarDrawer.Interop;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 弹层过滤规则：只认任务栏附近、非本进程、可见、不是任务栏自身的菜单/弹出窗口。
/// 这些纯规则决定了胶囊会不会被误隐藏，必须能在没有 WinEvent 钩子的测试进程里跑。
/// </summary>
public class TrayPopupWatcherTests
{
    private static NativeMethods.RECT Rect(int left, int top, int right, int bottom)
        => new() { Left = left, Top = top, Right = right, Bottom = bottom };

    [Fact]
    public void 弹层与任务栏相交时命中()
        => Assert.True(TrayPopupWatcher.Intersects(
            Rect(90, 10, 200, 50), Rect(0, 0, 100, 100), 0));

    [Fact]
    public void 弹层完全在任务栏外时不命中()
        => Assert.False(TrayPopupWatcher.Intersects(
            Rect(120, 10, 200, 50), Rect(0, 0, 100, 100), 0));

    [Fact]
    public void 余量把贴边弹层也算进来()
        => Assert.True(TrayPopupWatcher.Intersects(
            Rect(105, 10, 200, 50), Rect(0, 0, 100, 100), 8));

    [Fact]
    public void 本进程弹层不跟踪()
        => Assert.False(TrayPopupWatcher.ShouldTrack(
            true, Rect(10, 10, 50, 50), Rect(0, 0, 100, 100), 8,
            true, true, false, false, false, true));

    [Fact]
    public void 不可见弹层不跟踪()
        => Assert.False(TrayPopupWatcher.ShouldTrack(
            true, Rect(10, 10, 50, 50), Rect(0, 0, 100, 100), 8,
            false, false, false, false, false, true));

    [Fact]
    public void 任务栏自身不跟踪()
        => Assert.False(TrayPopupWatcher.ShouldTrack(
            true, Rect(10, 10, 50, 50), Rect(0, 0, 100, 100), 8,
            false, true, true, true, true, true));

    [Fact]
    public void 普通窗口抓鼠标即使碰到任务栏也不跟踪()
        => Assert.False(TrayPopupWatcher.ShouldTrack(
            true, Rect(90, 10, 200, 50), Rect(0, 0, 100, 100), 8,
            false, true, false, true, false, false));

    [Fact]
    public void 矩形相交的菜单要跟踪()
        => Assert.True(TrayPopupWatcher.ShouldTrack(
            true, Rect(90, 10, 200, 50), Rect(0, 0, 100, 100), 8,
            false, true, false, false, false, true));

    [Fact]
    public void 矩形没算出来但鼠标在任务栏上的菜单要跟踪()
        => Assert.True(TrayPopupWatcher.ShouldTrack(
            false, default, Rect(0, 0, 100, 100), 8,
            false, true, false, true, false, true));

    [Fact]
    public void 鼠标在任务栏上但只是普通窗口抓取不跟踪()
        => Assert.False(TrayPopupWatcher.ShouldTrack(
            false, default, Rect(0, 0, 100, 100), 8,
            false, true, false, true, false, false));

    [Fact]
    public void 鼠标在任务栏上的自定义弹出窗口要跟踪()
        => Assert.True(TrayPopupWatcher.ShouldTrack(
            false, default, Rect(0, 0, 100, 100), 8,
            false, true, false, true, true, false));

    [Fact]
    public void 屏幕中间的应用菜单不跟踪()
        => Assert.False(TrayPopupWatcher.ShouldTrack(
            true, Rect(500, 500, 600, 600), Rect(0, 0, 100, 100), 8,
            false, true, false, false, false, true));
}
