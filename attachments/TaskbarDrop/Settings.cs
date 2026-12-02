using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

internal sealed class Settings
{
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public bool AutoStart { get; set; } = true;
    public bool FirstRun { get; set; } = true;
    public bool Logging { get; set; }

    [JsonIgnore]
    public string FilePath { get; private set; } = "";

    public static Settings Load(string path)
    {
        var settings = new Settings();
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path));
                if (loaded != null) settings = loaded;
            }
        }
        catch
        {
            // 配置损坏时用默认值，不阻断启动
        }

        settings.FilePath = path;
        return settings;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json, Encoding.UTF8);
        }
        catch
        {
        }
    }

    /// <summary>把「开机自启」同步到 HKCU Run；失败只记日志。</summary>
    public void SyncAutoStart(Logger log)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key == null) return;

            const string valueName = "TaskbarDrop";
            if (AutoStart)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe)) key.SetValue(valueName, "\"" + exe + "\"");
            }
            else if (key.GetValue(valueName) != null)
            {
                key.DeleteValue(valueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            log.WriteLine("自启设置失败: " + ex.Message);
        }
    }
}
