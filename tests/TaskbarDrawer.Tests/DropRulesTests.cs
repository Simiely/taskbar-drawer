using TaskbarDrawer.Core.Drop;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 拖放解析的纯规则：按钮名称清洗、外壳按钮排除、名称评分与 Appid 判定。
/// 这些规则决定「拖到哪个图标上打开什么」，一旦回归就是误启动，必须有护栏。
/// </summary>
public class DropRulesTests
{
    [Theory]
    [InlineData("记事本 - 1 个运行窗口", "记事本")]
    [InlineData("Notepad - running window", "Notepad")]
    [InlineData("微信 - 已固定", "微信")]
    [InlineData("Explorer - pinned", "Explorer")]
    public void Clean_Removes_State_Suffixes(string raw, string expected)
    {
        Assert.Equal(expected, ButtonName.Clean(raw));
    }

    [Theory]
    [InlineData("Visual Studio Code - Insiders")]
    [InlineData("Blender 4.2 - 建模")]
    public void Clean_Keeps_Names_That_Are_Not_State_Suffixes(string raw)
    {
        Assert.Equal(raw, ButtonName.Clean(raw));
    }

    [Theory]
    [InlineData("开始", true)]
    [InlineData("Start", true)]
    [InlineData("搜索", true)]
    [InlineData("显示桌面", true)]
    [InlineData("记事本", false)]
    [InlineData("Photoshop", false)]
    public void IsShellLabel_Only_Matches_Shell_Buttons(string name, bool expected)
    {
        Assert.Equal(expected, ButtonName.IsShellLabel(name));
    }

    [Fact]
    public void Score_Prefers_Exact_Then_Contained()
    {
        Assert.Equal(1000, ButtonName.Score("记事本", "记事本"));
        Assert.True(ButtonName.Score("记事本", "记事本 - 1 个运行窗口") >= 400);
        Assert.True(ButtonName.Score("Visual Studio Code", "Code") >= 200);
        Assert.Equal(0, ButtonName.Score("记事本", "Photoshop"));
        Assert.Equal(0, ButtonName.Score("记事本", null));
    }

    [Theory]
    [InlineData("Visual Studio Code", "visualstudiocode")]
    [InlineData("微信 WeChat", "微信wechat")]
    [InlineData("Notepad++", "notepad")]
    public void Normalize_Drops_Separators_And_Case(string raw, string expected)
    {
        Assert.Equal(expected, ButtonName.Normalize(raw));
    }

    [Theory]
    [InlineData("Appid: {6D809377-6AF0-444B-8957-A3773F02200E}\\Notepad\\notepad.exe", true)]
    [InlineData("appid: 12345", true)]
    [InlineData("StartButton", false)]
    [InlineData("NotifyItemIcon", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsAppId_Only_Accepts_Appid_Prefix(string? automationId, bool expected)
    {
        Assert.Equal(expected, AutomationIdResolver.IsAppId(automationId));
    }

    [Fact]
    public void LaunchTarget_Keeps_Exe_Arguments()
    {
        var target = LaunchTarget.Exe(@"C:\Tools\viewer.exe", "--reuse");

        Assert.False(target.IsAumid);
        Assert.Equal(@"C:\Tools\viewer.exe", target.Path);
        Assert.Equal("--reuse", target.ArgumentsPrefix);
    }

    [Fact]
    public void LaunchTarget_Aumid_Is_Marked_As_Packaged()
    {
        var target = LaunchTarget.Aumid("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App");

        Assert.True(target.IsAumid);
        Assert.Equal("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", target.Path);
    }
}
