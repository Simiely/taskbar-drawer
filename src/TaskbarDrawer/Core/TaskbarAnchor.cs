using TaskbarDrawer.Interop;

namespace TaskbarDrawer.Core;

/// <summary>
/// 任务栏贴附几何：决定胶囊「贴在哪、还剩多少空间」的纯规则。
/// 不碰任何窗口句柄，四种任务栏位置（底 / 顶 / 左 / 右）都能直接测；
/// UI 只负责把算出来的矩形交给 ShowAt。
/// </summary>
public static class TaskbarAnchor
{
    /// <summary>竖排任务栏（高于宽）：胶囊向上叠，否则向左叠。</summary>
    public static bool IsVertical(NativeMethods.RECT bar) => bar.Height > bar.Width;

    /// <summary>起始锚点：优先托盘区；拿不到托盘区时退回任务栏末端。</summary>
    public static NativeMethods.RECT Start(NativeMethods.RECT bar, NativeMethods.RECT? tray)
        => tray is { } rect && !rect.IsEmpty ? rect : bar;

    /// <summary>
    /// 全屏窗口和任务栏在同一块屏时才整体让位；
    /// 副屏全屏游戏不该把主屏胶囊也藏起来。
    /// </summary>
    public static bool ShouldHideAll(string fullscreenDevice, string taskbarDevice)
        => fullscreenDevice != null && DisplayRules.BelongsTo(taskbarDevice, fullscreenDevice);

    /// <summary>
    /// 下一个槽位：竖排从锚点向上、横排从锚点向左，尺寸由调用方给出。
    /// 越过任务栏起点（会压到开始按钮）时返回 <c>null</c>，调用方隐藏这一枚。
    /// </summary>
    public static NativeMethods.RECT? Next(
        NativeMethods.RECT anchor, NativeMethods.RECT bar, int width, int height, int gap)
    {
        if (width <= 0 || height <= 0) return null;

        int x, y;
        if (IsVertical(bar))
        {
            x = bar.Left + (bar.Width - width) / 2;
            y = anchor.Top - gap - height;
            if (y < bar.Top + 4) return null;
        }
        else
        {
            x = anchor.Left - gap - width;
            y = bar.Top + (bar.Height - height) / 2;
            if (x < bar.Left + 4) return null;
        }

        return new NativeMethods.RECT { Left = x, Top = y, Right = x + width, Bottom = y + height };
    }
}
