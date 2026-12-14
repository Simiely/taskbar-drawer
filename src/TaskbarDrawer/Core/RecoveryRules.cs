namespace TaskbarDrawer.Core;

/// <summary>
/// 强杀恢复的纯判断规则：输入全是「现在观察到的状态」，不碰原生调用。
/// 以前这些条件散在 WindowRecovery.Recover 的 I/O 循环里，改动只能靠人工回归。
/// </summary>
public static class RecoveryRules
{
    /// <summary>
    /// 记录里的窗口现在还该不该救回来。
    /// 句柄会被系统复用，所以不能只看句柄：进程身份、标题、当前可见性都要对得上。
    /// </summary>
    public static bool ShouldRecover(
        bool windowExists,
        int recordedProcessId,
        int actualProcessId,
        bool identityMatches,
        string recordedTitle,
        string actualTitle,
        bool visible)
    {
        if (!windowExists) return false;
        if (recordedProcessId != 0 && actualProcessId != recordedProcessId) return false;
        if (!identityMatches) return false;
        if (!string.Equals(recordedTitle, actualTitle, StringComparison.Ordinal)) return false;
        // 已经可见：它自己回来了或用户已处理，不要再碰。
        if (visible) return false;
        return true;
    }

    /// <summary>写盘去重用的签名：句柄排序后拼接，顺序不同但集合相同的两次调用视为同一份。</summary>
    public static string Signature(IEnumerable<long> handles) =>
        string.Join(",", handles.OrderBy(value => value));
}
