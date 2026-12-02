#nullable enable
namespace TaskbarDrawer.Core.Drop;

/// <summary>把拖放模块的日志接到主程序的 Diagnostics，避免整套日志/文件逻辑重复。</summary>
internal sealed class DropLog
{
    private readonly Action<string> write;

    public DropLog(Action<string> write) => this.write = write;

    public void WriteLine(string message) => write(message);
}
