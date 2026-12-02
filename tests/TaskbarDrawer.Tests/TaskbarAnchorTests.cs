using TaskbarDrawer.Core;
using TaskbarDrawer.Interop;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 任务栏贴附几何：四种任务栏位置 + 托盘缺失 + 全屏让位。
/// 这些规则以前埋在 TaskbarChipLayer 的 2 s 定时器里，只能实机看效果。
/// </summary>
public class TaskbarAnchorTests
{
    private static NativeMethods.RECT Rect(int left, int top, int right, int bottom)
        => NativeMethods.RECT.FromLTRB(left, top, right, bottom);

    [Theory]
    [InlineData(0, 0, 2560, 48, false)]   // 底部横向
    [InlineData(0, 0, 48, 1440, true)]    // 左侧竖向
    [InlineData(0, 0, 1920, 60, false)]
    public void 竖排任务栏按高宽判定(int l, int t, int r, int b, bool vertical)
        => Assert.Equal(vertical, TaskbarAnchor.IsVertical(Rect(l, t, r, b)));

    [Fact]
    public void 起始锚点优先托盘区()
        => Assert.Equal(
            Rect(2480, 0, 2560, 48),
            TaskbarAnchor.Start(Rect(0, 0, 2560, 48), Rect(2480, 0, 2560, 48)));

    [Fact]
    public void 没有托盘区时退回任务栏末端()
        => Assert.Equal(
            Rect(0, 0, 2560, 48),
            TaskbarAnchor.Start(Rect(0, 0, 2560, 48), null));

    [Fact]
    public void 空托盘矩形也退回任务栏()
        => Assert.Equal(
            Rect(0, 0, 2560, 48),
            TaskbarAnchor.Start(Rect(0, 0, 2560, 48), Rect(0, 0, 0, 0)));

    [Theory]
    [InlineData(@"\\.\DISPLAY1", @"\\.\DISPLAY1", true)]
    [InlineData(@"\\.\DISPLAY1", @"\\.\DISPLAY2", false)]
    public void 只有全屏与任务栏同屏才整体让位(string fullscreen, string taskbar, bool expected)
        => Assert.Equal(expected, TaskbarAnchor.ShouldHideAll(fullscreen, taskbar));

    [Fact]
    public void 没有全屏窗口或任务栏屏未知时不让位()
    {
        Assert.False(TaskbarAnchor.ShouldHideAll(null, @"\\.\DISPLAY1"));
        Assert.False(TaskbarAnchor.ShouldHideAll(@"\\.\DISPLAY1", null));
    }

    [Fact]
    public void 横排从锚点向左排_并垂直居中()
    {
        var placed = TaskbarAnchor.Next(Rect(1000, 0, 1100, 48), Rect(0, 0, 2560, 48), 100, 36, 4);
        Assert.Equal(Rect(896, 6, 996, 42), placed);
    }

    [Fact]
    public void 横排放不下时返回空_不压开始按钮()
        => Assert.Null(TaskbarAnchor.Next(Rect(104, 0, 204, 48), Rect(0, 0, 2560, 48), 100, 36, 4));

    [Fact]
    public void 竖排从锚点向上排_并水平居中()
    {
        var placed = TaskbarAnchor.Next(Rect(0, 1300, 48, 1340), Rect(0, 0, 48, 1440), 40, 42, 4);
        Assert.Equal(Rect(4, 1254, 44, 1296), placed);
    }

    [Fact]
    public void 竖排放不下时返回空()
        => Assert.Null(TaskbarAnchor.Next(Rect(0, 44, 48, 84), Rect(0, 0, 48, 1440), 40, 42, 4));

    [Fact]
    public void 尺寸非法时直接返回空()
        => Assert.Null(TaskbarAnchor.Next(Rect(0, 0, 100, 100), Rect(0, 0, 100, 48), 0, 36, 4));
}
