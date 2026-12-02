using TaskbarDrawer.Interop;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 顶层判定：事件认回会收到子窗口（Chrome Legacy Window、FolderView 等），
/// 子窗口必须被排除，否则 SetWindowPos 会按父窗相对坐标摆位，窗口整体偏移。
/// </summary>
public class WindowTopLevelTests
{
    private static readonly IntPtr Top = new(0x100);
    private static readonly IntPtr Child = new(0x200);

    [Fact]
    public void 顶层窗口返回真()
        => Assert.True(NativeMethods.IsTopLevel(Top, _ => Top));

    [Fact]
    public void 子窗口返回假()
        => Assert.False(NativeMethods.IsTopLevel(Child, _ => Top));

    [Fact]
    public void 空句柄返回假()
        => Assert.False(NativeMethods.IsTopLevel(IntPtr.Zero, _ => IntPtr.Zero));
}
