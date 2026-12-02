using System.IO;

internal sealed class AppPaths
{
    /// <summary>绿色便携：设置与日志都放在 exe 所在目录，删目录即清理干净。</summary>
    public string Root { get; } =
        Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string LogDirectory => Path.Combine(Root, "logs");

    /// <summary>把旧版 %APPDATA%\TaskbarDrop 的设置与日志搬到程序目录，随后删除旧目录。</summary>
    public static void MigrateLegacy(string root)
    {
        try
        {
            var legacy = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskbarDrop");
            if (string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase))
                return;
            if (!Directory.Exists(legacy)) return;

            var legacySettings = Path.Combine(legacy, "settings.json");
            var settings = Path.Combine(root, "settings.json");
            if (File.Exists(legacySettings) && !File.Exists(settings)) File.Copy(legacySettings, settings);

            var legacyLogs = Path.Combine(legacy, "logs");
            if (Directory.Exists(legacyLogs))
            {
                var logs = Path.Combine(root, "logs");
                Directory.CreateDirectory(logs);
                foreach (var file in Directory.EnumerateFiles(legacyLogs, "*.log"))
                {
                    var destination = Path.Combine(logs, Path.GetFileName(file));
                    if (!File.Exists(destination)) File.Copy(file, destination);
                }
            }

            Directory.Delete(legacy, recursive: true);
        }
        catch
        {
            // 迁移失败不阻断启动，下次启动再试
        }
    }
}
