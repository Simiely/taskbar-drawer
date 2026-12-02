namespace TaskbarDrawer.Core;

/// <summary>一块网卡的瞬时网速（字节/秒）。</summary>
public readonly record struct NetworkInterfaceSpeed(
    string Id,
    string Name,
    bool IsUp,
    double UpBytesPerSecond,
    double DownBytesPerSecond);

/// <summary>
/// 多网卡瞬时网速：用两次累计采样求差。第一次采样只建立基线（速度为 0），
/// 之后每次采样返回距上次的平均速度；网卡消失时清掉基线，重新插入不会算出巨大差值。
/// </summary>
public sealed class NetworkSpeedTracker
{
    private readonly Dictionary<string, Baseline> _previous = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<NetworkInterfaceSpeed> Sample(
        IReadOnlyList<NetworkInterfaceSample> interfaces, DateTime now)
    {
        var result = new List<NetworkInterfaceSpeed>(interfaces.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in interfaces)
        {
            seen.Add(item.Id);
            bool hasBaseline = _previous.TryGetValue(item.Id, out var previous);
            double seconds = hasBaseline ? (now - previous.At).TotalSeconds : 0;

            result.Add(seconds > 0.05
                ? new NetworkInterfaceSpeed(item.Id, item.Name, item.IsUp,
                    Rate(previous.Sent, item.Sent, seconds),
                    Rate(previous.Received, item.Received, seconds))
                : new NetworkInterfaceSpeed(item.Id, item.Name, item.IsUp, 0, 0));

            _previous[item.Id] = new Baseline(item.Received, item.Sent, now);
        }

        foreach (string id in _previous.Keys.Where(id => !seen.Contains(id)).ToArray())
            _previous.Remove(id);

        return result;
    }

    private static double Rate(ulong previous, ulong current, double seconds)
        => current >= previous ? (current - previous) / seconds : 0;

    private readonly record struct Baseline(ulong Received, ulong Sent, DateTime At);
}
