using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TaskbarDrawer.Interop;

/// <summary>
/// 合并任务栏按钮时 Windows 用「应用图标」而不是窗口图标，WM_SETICON 画的场景角标会消失。
/// 这里补 ITaskbarList3::SetOverlayIcon，把同一枚场景标识压到任务栏按钮右下角。
///
/// 微软文档要点：覆盖图钉在任务栏按钮上而不是单个窗口缩略图上，所以是「按组」的；
/// 同一组里最后收到的那枚生效，旧的那枚要等它被 NULL 清掉才会恢复；
/// 只有默认大图标模式下才显示。
/// </summary>
public static class TaskbarOverlay
{
    private static ITaskbarList3 _list;
    private static bool _initialized;
    private static bool _failed;
    private static bool? _combined;

    /// <summary>
    /// 任务栏是否合并按钮：TaskbarGlomLevel 0（始终合并）/ 1（占满时合并）都按合并处理，
    /// 2 才是「从不合并」。读不到时按合并处理——宁可多设一次覆盖图标。
    /// </summary>
    public static bool IsCombined
    {
        get
        {
            if (_combined.HasValue) return _combined.Value;
            bool combined = true;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                object raw = key?.GetValue("TaskbarGlomLevel");
                if (raw is int level) combined = level != 2;
            }
            catch
            {
                // 读注册表失败不影响功能，按合并处理。
            }
            _combined = combined;
            return combined;
        }
    }

    /// <summary>给 hwnd 的任务栏按钮挂覆盖图标；icon=Zero 时清除。返回是否调用成功。</summary>
    public static bool SetOverlay(IntPtr hwnd, IntPtr icon, string description)
    {
        if (hwnd == IntPtr.Zero || _failed) return false;
        try
        {
            _list ??= (ITaskbarList3)new TaskbarListClass();
            if (!_initialized)
            {
                _list.HrInit();
                _initialized = true;
            }
            _list.SetOverlayIcon(hwnd, icon, description);
            return true;
        }
        catch (Exception ex)
        {
            // 任务栏组件不可用（系统精简 / 非 Explorer 外壳）：只记一次，之后不再尝试。
            _failed = true;
            Diagnostics.Write("taskbar overlay", ex);
            return false;
        }
    }

    [ComImport]
    [Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, int flags);
        void RegisterTab(IntPtr tab, IntPtr mdi);
        void UnregisterTab(IntPtr tab);
        void SetTabOrder(IntPtr tab, IntPtr insertBefore);
        void SetTabActive(IntPtr tab, IntPtr mdi, uint reserved);
        void ThumbBarAddButtons(IntPtr hwnd, uint count, IntPtr buttons);
        void ThumbBarUpdateButtons(IntPtr hwnd, uint count, IntPtr buttons);
        void ThumbBarSetImageList(IntPtr hwnd, IntPtr imageList);
        void SetOverlayIcon(IntPtr hwnd, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
    }

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarListClass
    {
    }
}
