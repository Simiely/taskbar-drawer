using TaskbarDrawer.Core;

namespace TaskbarDrawer.UI;

/// <summary>摘要用的网卡状态：只要 Id / 名称 / 是否在线，不关心速率。</summary>
public readonly record struct NetworkInterfaceStatus(string Id, string Name, bool IsUp);

/// <summary>
/// 网卡菜单与摘要的纯文案规则：哪块是默认路由、菜单行怎么写、选中项怎么描述。
/// 面板只负责把这些文字摆到控件上；规则本身不依赖真实网卡，可直接单测。
/// </summary>
public static class NetworkInterfacePresentation
{
    /// <summary>菜单里标「默认」的那块网卡；没有默认路由时返回 null。</summary>
    public static NetworkInterfaceChoice? DefaultRoute(IReadOnlyList<NetworkInterfaceChoice> choices)
    {
        if (choices == null) return null;
        foreach (var choice in choices)
        {
            if (choice.IsDefaultRoute) return choice;
        }
        return null;
    }

    /// <summary>菜单行名称：默认路由 / 未连接后缀。</summary>
    public static string MenuName(NetworkInterfaceChoice choice)
    {
        string name = choice.Name;
        if (choice.IsDefaultRoute) name += " · 默认";
        if (!choice.IsUp) name += "（未连接）";
        return name;
    }

    /// <summary>单块网卡的网速文字；离线显示破折号而不是 0。</summary>
    public static string SpeedText(bool online, double up, double down)
        => online
            ? $"↑ {SystemMetricsMath.FormatSpeed(up)}  ↓ {SystemMetricsMath.FormatSpeed(down)}"
            : "—";

    /// <summary>「自动」项的网速：跟随默认路由；没有默认路由时按在线显示 0。</summary>
    public static string AutomaticSpeedText(NetworkInterfaceChoice? defaultRoute)
        => SpeedText(defaultRoute?.IsUp ?? true,
            defaultRoute?.UpBytesPerSecond ?? 0,
            defaultRoute?.DownBytesPerSecond ?? 0);

    /// <summary>面板「网卡」摘要：自动 / 选中网卡名 / 未连接 / 已移除。</summary>
    public static string Summary(IReadOnlyList<NetworkInterfaceStatus> interfaces, string selectedId)
    {
        if (string.IsNullOrEmpty(selectedId)) return "自动";
        if (interfaces == null) return "已移除 · 自动";

        foreach (var item in interfaces)
        {
            if (!string.Equals(item.Id, selectedId, StringComparison.OrdinalIgnoreCase)) continue;
            return item.IsUp ? item.Name : $"{item.Name}（未连接）";
        }

        // 选中的网卡已拔出 / 被禁用：实际统计会回退自动，摘要要说清楚。
        return "已移除 · 自动";
    }
}
