using TaskbarDrawer.Core;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>新建场景默认名：数字 1、2、3…，被占用就取最小的空号。</summary>
public class WorkspaceServiceNamingTests
{
    [Fact]
    public void 空列表从1开始()
        => Assert.Equal("1", WorkspaceService.NextNumericName(Array.Empty<string>()));

    [Fact]
    public void 已占用1时得到2()
        => Assert.Equal("2", WorkspaceService.NextNumericName(new[] { "1" }));

    [Fact]
    public void 取最小空号而不是最大值加一()
        => Assert.Equal("2", WorkspaceService.NextNumericName(new[] { "1", "3" }));

    [Fact]
    public void 空名字不参与占号()
        => Assert.Equal("1", WorkspaceService.NextNumericName(new[] { "", null, "写作" }));
}
