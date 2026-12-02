#nullable enable
namespace TaskbarDrawer.Core.Drop;

/// <summary>解析结果：普通 exe（可带固定参数）或打包应用 AUMID。</summary>
internal sealed record LaunchTarget(string Path, string ArgumentsPrefix, bool IsAumid)
{
    public static LaunchTarget Exe(string path, string? argumentsPrefix = null) =>
        new(path, argumentsPrefix ?? "", false);

    public static LaunchTarget Aumid(string aumid) => new(aumid, "", true);

    public override string ToString() => IsAumid ? "aumid:" + Path : Path;
}