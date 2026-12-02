namespace TaskbarDrawer.Core;

/// <summary>一块网卡的一次累计采样。</summary>
public readonly record struct NetworkInterfaceSample(
    string Id,
    string Name,
    string Description,
    bool IsUp,
    int IpV4Index,
    long Speed,
    ulong Received,
    ulong Sent);

/// <summary>
/// 网速统计哪块网卡的纯规则：手动选择（在线时）→ 默认路由 → 在线网卡里流量最大。
/// 抽出来便于单测，不依赖真实网卡。
/// </summary>
public static class NetworkInterfaceRules
{
    /// <summary>设置值为空字符串 = 自动跟随默认路由。</summary>
    public const string Automatic = "";

    public static NetworkInterfaceSample? Pick(
        IReadOnlyList<NetworkInterfaceSample> samples,
        int defaultRouteIndex,
        string preferredId)
    {
        if (samples == null || samples.Count == 0) return null;

        // 用户手动选的网卡只要还在列表里就用它，即使当前未连接：
        // 断开期间网速为 0，重新连接后继续统计，选择不会跳回自动。
        if (!string.IsNullOrEmpty(preferredId))
        {
            foreach (var sample in samples)
            {
                if (string.Equals(sample.Id, preferredId, StringComparison.OrdinalIgnoreCase))
                    return sample;
            }
        }

        // 默认路由网卡：GetBestInterface 返回的 IPv4 索引与网卡属性里的 Index 对应。
        if (defaultRouteIndex > 0)
        {
            foreach (var sample in samples)
            {
                if (sample.IsUp && sample.IpV4Index == defaultRouteIndex) return sample;
            }
        }

        // 没有默认路由（断网 / VPN 占满）：选在线网卡里累计流量最大的那块。
        NetworkInterfaceSample? best = null;
        foreach (var sample in samples)
        {
            if (!sample.IsUp) continue;
            if (best == null || sample.Received + sample.Sent > best.Value.Received + best.Value.Sent)
                best = sample;
        }
        return best;
    }
}
