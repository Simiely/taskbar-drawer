using TaskbarDrawer.UI;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>界面签名拼法：值用 | 分隔、条目用 ; 收尾、空值统一记作 -。</summary>
public class StateSignatureTests
{
    [Fact]
    public void 值用竖线分隔_空值记作破折号()
        => Assert.Equal("-|a|b", StateSignature.Join(new[] { "", "a", "b" }));

    [Fact]
    public void 条目用分号收尾()
        => Assert.Equal("a|b;c|d;", StateSignature.Concat(new[] { "a|b", "c|d" }));

    [Fact]
    public void 没有条目时是空串()
        => Assert.Equal("", StateSignature.Concat(Array.Empty<string>()));
}
