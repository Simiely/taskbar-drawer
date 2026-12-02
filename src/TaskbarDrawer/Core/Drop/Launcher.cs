#nullable enable
using System.ComponentModel;
using System.Diagnostics;

namespace TaskbarDrawer.Core.Drop;

/// <summary>启动目标：普通 exe 直接 Start，需要提权的目标自动用 runas 重试；UWP 走执行别名。</summary>
internal sealed class Launcher
{
    private readonly DropLog log;
    private readonly UwpAlias uwp;

    public Launcher(DropLog log)
    {
        this.log = log;
        uwp = new UwpAlias(log);
    }

    public void Launch(LaunchTarget target, string[] files)
    {
        if (target.IsAumid)
        {
            LaunchUwp(target.Path, files);
            return;
        }

        var arguments = string.Join(" ", files.Select(Quote));
        if (!string.IsNullOrWhiteSpace(target.ArgumentsPrefix))
            arguments = (target.ArgumentsPrefix + " " + arguments).Trim();

        Start(target.Path, arguments);
    }

    private void LaunchUwp(string aumid, string[] files)
    {
        if (aumid.IndexOf('!') <= 0)
        {
            log.WriteLine($"UWP 标识无效: {aumid}");
            return;
        }

        var alias = uwp.Find(aumid);
        if (alias == null)
        {
            log.WriteLine($"UWP 无执行别名，暂不支持: {aumid}");
            return;
        }

        foreach (var file in files) Start(alias, Quote(file));
    }

    private void Start(string path, string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Arguments = arguments });
            log.WriteLine($"已启动: \"{path}\" {arguments}".TrimEnd());
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 740)
        {
            StartElevated(path, arguments);
        }
        catch (Exception ex)
        {
            log.WriteLine("启动失败: " + ex.Message);
        }
    }

    private void StartElevated(string path, string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                Arguments = arguments,
                Verb = "runas"
            });
            log.WriteLine($"已以管理员启动: \"{path}\" {arguments}".TrimEnd());
        }
        catch (Exception ex)
        {
            log.WriteLine("管理员启动失败: " + ex.Message);
        }
    }

    private static string Quote(string path) => "\"" + path.Replace("\"", "\\\"") + "\"";
}