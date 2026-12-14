using System.IO;
using System.Text.Json;
using TaskbarDrawer.Interop;

namespace TaskbarDrawer.Core;

/// <summary>
/// 孤儿窗口回收。
/// 正常退出和程序崩溃都有 ReleaseAll 兜底，但「任务管理器结束进程」和断电没有机会执行任何代码，
/// 被 SW_HIDE 的窗口会停在「不在屏幕、也不在任务栏」的状态。
/// 所以把当前仍被隐藏的窗口写进一个小文件；下次启动时，仍然隐藏且身份对得上的窗口直接交回任务栏。
/// </summary>
public static class WindowRecovery
{
    private sealed class Entry
    {
        public long Handle { get; set; }
        public string Title { get; set; }
        public uint ProcessId { get; set; }
        public long ProcessStartTicks { get; set; }
    }

    private static string _folder;

    /// <summary>测试用：把落盘目录指到临时目录，避免碰真实用户路径。</summary>
    internal static void OverrideFolder(string folder) => _folder = folder;

    private static string FilePath => Path.Combine(_folder ?? AppSettings.Folder, "recovery.json");

    private static string _lastSignature;

    /// <summary>
    /// 记录当前仍被隐藏的窗口。隐藏集合没变化就不写盘，避免定时兜底产生无意义 IO。
    /// </summary>
    public static void Save(IReadOnlyCollection<StashedWindow> items)
    {
        var hidden = items.Where(i => i.Hidden).ToArray();
        string signature = string.Join(",", hidden.Select(i => i.Handle.ToInt64()).OrderBy(v => v));
        if (signature == _lastSignature) return;

        try
        {
            if (hidden.Length == 0)
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
            }
            else
            {
                WriteEntries(hidden.Select(i => new Entry
                {
                    Handle = i.Handle.ToInt64(),
                    Title = i.Title,
                    ProcessId = i.ProcessId,
                    ProcessStartTicks = i.ProcessStartTime?.Ticks ?? 0
                }).ToArray());
            }

            // 写盘成功后才记住签名：失败（磁盘满 / 被占用）时下一轮还会重试。
            _lastSignature = signature;
        }
        catch
        {
            // 落盘失败不影响收纳本身：最坏情况只是这一次强杀救不回来。
        }
    }

    /// <summary>
    /// 启动时回收上次遗留的隐藏窗口：仍然存在、进程身份和标题都对得上、且仍然不可见的才动。
    /// 句柄会被系统复用，所以不能只看句柄。
    /// </summary>
    public static int Recover()
    {
        if (!File.Exists(FilePath)) return 0;

        int recovered = 0;
        var remaining = new List<Entry>();
        try
        {
            var entries = JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(FilePath));
            foreach (var entry in entries ?? Array.Empty<Entry>())
            {
                var hwnd = new IntPtr(entry.Handle);
                if (!NativeMethods.IsWindow(hwnd)) continue;

                NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                // 判定规则见 RecoveryRules：句柄会被复用，所以进程身份 / 标题 / 可见性都要对得上。
                // 已经可见的说明它自己回来了或用户已处理，不要再碰。
                if (!RecoveryRules.ShouldRecover(
                        windowExists: true,
                        recordedProcessId: (int)entry.ProcessId,
                        actualProcessId: (int)pid,
                        identityMatches: ProcessIdentityMatches(pid, entry.ProcessStartTicks),
                        recordedTitle: entry.Title,
                        actualTitle: NativeMethods.Title(hwnd),
                        visible: NativeMethods.IsWindowVisible(hwnd)))
                    continue;

                // 显示成最小化：窗口回到任务栏，但不抢焦点、不打断开机流程。
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWMINNOACTIVE);
                if (NativeMethods.IsWindowVisible(hwnd)) recovered++;
                else remaining.Add(entry);

                // 收纳时同簇弹窗是跟着一起藏起来的；强杀之后主窗口救回来了，弹窗还停在隐形状态，
                // 应用会看起来「卡在对话框上」。这里把它放回来。
                RestoreOwnedPopup(hwnd);
            }
        }
        catch
        {
            // 文件损坏 / 无权限：按「没有恢复记录」处理。
            Clear();
            return recovered;
        }

        // 没救回来的记录留到下次启动再试；全部处理干净才删除文件。
        if (remaining.Count == 0) Clear();
        else WriteEntries(remaining);
        return recovered;
    }

    /// <summary>
    /// 把「被我们一起藏起来」的同簇弹窗放回来。只动最后激活的那一层，
    /// 且必须仍存在、仍有 owner、当前不可见——避免误显示应用自己故意藏起来的窗口。
    /// </summary>
    private static void RestoreOwnedPopup(IntPtr owner)
    {
        IntPtr popup = NativeMethods.GetLastActivePopup(owner);
        if (popup == IntPtr.Zero || popup == owner) return;
        if (NativeMethods.Owner(popup) == IntPtr.Zero) return;
        if (NativeMethods.IsWindowVisible(popup)) return;
        NativeMethods.ShowWindow(popup, NativeMethods.SW_SHOWNA);
    }

    /// <summary>
    /// 进程身份校验：PID 会被系统复用，只比 PID + 标题可能认错窗口。
    /// 记录里存了启动时间时按启动时间严格比对；读不到（权限 / 进程已退出）就放弃这一条。
    /// </summary>
    private static bool ProcessIdentityMatches(uint pid, long startTicks)
    {
        if (startTicks == 0) return true;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)pid);
            return process.StartTime.ToUniversalTime().Ticks == startTicks;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>原子写入一组回收记录（临时文件 + 替换），由 Save / Recover 共用。</summary>
    private static void WriteEntries(IReadOnlyCollection<Entry> entries)
    {
        Directory.CreateDirectory(AppSettings.Folder);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(entries));
        File.Move(temp, FilePath, true);
    }

    /// <summary>正常退出时调用：窗口已被主动放回任务栏，回收记录不再需要。</summary>
    public static void Clear()
    {
        _lastSignature = null;
        try
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        catch
        {
            // 删不掉也不影响下次启动：下次会用可见性校验跳过已还原的窗口。
        }
    }
}
