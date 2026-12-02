using Microsoft.Win32;

namespace TaskbarDrawer.Core;

/// <summary>托盘图标固定的结果。</summary>
public enum TrayPromotionResult
{
    /// <summary>Explorer 还没创建本 exe 的通知区条目，稍后重试。</summary>
    Pending,

    /// <summary>刚把 IsPromoted 写成 1。</summary>
    Promoted,

    /// <summary>已经是固定显示，无需改写。</summary>
    AlreadyPromoted,

    /// <summary>注册表不可写或其它异常；不再重试。</summary>
    Failed
}

/// <summary>
/// 把本程序的托盘图标固定显示在通知区（Win11 的「始终显示」）。
/// Explorer 为每个托盘图标在 HKCU\Control Panel\NotifyIconSettings 下建一个子键，
/// IsPromoted=1 即固定显示；条目由 Explorer 在 NotifyIcon 创建后延迟写入，所以要重试。
/// 只改 ExecutablePath 与当前 exe 完全一致的条目，不碰其它程序、不重启 Explorer。
/// </summary>
public static class TrayIconPromotion
{
    private const string RootPath = @"Control Panel\NotifyIconSettings";
    private const string ExecutableValue = "ExecutablePath";
    private const string PromotedValue = "IsPromoted";

    public static TrayPromotionResult TryPromote(string executablePath, out string message)
    {
        message = "";
        if (string.IsNullOrWhiteSpace(executablePath)) return TrayPromotionResult.Pending;

        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(RootPath);
            if (root == null) return TrayPromotionResult.Pending;

            foreach (string name in root.GetSubKeyNames())
            {
                using var entry = root.OpenSubKey(name);
                if (entry?.GetValue(ExecutableValue) is not string path) continue;
                if (!string.Equals(path, executablePath, StringComparison.OrdinalIgnoreCase)) continue;

                if (entry.GetValue(PromotedValue) is int promoted && promoted == 1)
                {
                    message = $"托盘图标已在通知区（{name}）";
                    return TrayPromotionResult.AlreadyPromoted;
                }

                using var writable = root.OpenSubKey(name, writable: true);
                if (writable == null)
                {
                    message = $"通知区条目不可写（{name}）";
                    return TrayPromotionResult.Failed;
                }

                writable.SetValue(PromotedValue, 1, RegistryValueKind.DWord);
                message = $"已把托盘图标固定到通知区（{name}）";
                return TrayPromotionResult.Promoted;
            }

            message = "Explorer 还没创建本程序的通知区条目";
            return TrayPromotionResult.Pending;
        }
        catch (Exception ex)
        {
            message = "写通知区设置失败：" + ex.Message;
            return TrayPromotionResult.Failed;
        }
    }
}
