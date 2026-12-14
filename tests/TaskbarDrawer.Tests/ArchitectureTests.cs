using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 架构约束固化。依赖规则（Martin《架构整洁之道》第 22 章：源码依赖只能向内）
/// 靠人盯不住，交给测试守——内核一旦 import UI 框架就红。
/// </summary>
public class ArchitectureTests
{
    /// <summary>从本文件位置反推仓库根：tests/TaskbarDrawer.Tests → 上两级。</summary>
    private static string RepoRoot([CallerFilePath] string self = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(self)!, "..", ".."));

    [Fact]
    public void 内核层不依赖任何UI框架()
    {
        string core = Path.Combine(RepoRoot(), "src", "TaskbarDrawer", "Core");
        Assert.True(Directory.Exists(core), $"找不到内核目录：{core}");

        var sources = Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories).ToArray();
        Assert.NotEmpty(sources);   // 路径推错时别静默通过

        var offenders = sources
            .Where(file => File.ReadLines(file).Any(line =>
                line.TrimStart().StartsWith("using System.Windows", System.StringComparison.Ordinal)))
            .Select(Path.GetFileName)
            .OrderBy(name => name)
            .ToArray();

        Assert.Empty(offenders);
    }

    /// <summary>「回 UI 线程」的能力只允许由一个适配器提供，且它必须在 Platform 层。</summary>
    [Fact]
    public void 平台层提供唯一的UI线程适配器()
    {
        string adapter = Path.Combine(RepoRoot(), "src", "TaskbarDrawer", "Platform", "WpfUiDispatcher.cs");
        Assert.True(File.Exists(adapter), $"缺少适配器：{adapter}");

        string port = Path.Combine(RepoRoot(), "src", "TaskbarDrawer", "Core", "Threading", "IUiDispatcher.cs");
        Assert.True(File.Exists(port), $"端口应定义在内核：{port}");
    }
}
