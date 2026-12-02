namespace TaskbarDrawer.Core;

/// <summary>
/// 系统监控刷新间隔：合法区间、面板可选档位与轮换规则。
/// 以前 AppSettings 夹 1–10、SystemMetricsService 再夹一次、面板自己存 {1,2,5}，三处各写一份。
/// </summary>
public static class MonitorIntervalRules
{
    public const int MinSeconds = 1;
    public const int MaxSeconds = 10;

    /// <summary>面板「刷新间隔」可点的档位，顺序即轮换顺序。</summary>
    public static readonly IReadOnlyList<int> Options = new[] { 1, 2, 5 };

    /// <summary>配置 / 服务层统一夹取：0 秒会变成忙轮询，超过 10 秒没必要。</summary>
    public static int Normalize(int seconds)
        => seconds < MinSeconds ? MinSeconds
         : seconds > MaxSeconds ? MaxSeconds
         : seconds;

    /// <summary>点一下切到下一档：1 → 2 → 5 → 1；不认识的值按第一档处理。</summary>
    public static int Next(int current)
    {
        for (int index = 0; index < Options.Count; index++)
        {
            if (Options[index] == current)
                return Options[(index + 1) % Options.Count];
        }
        return Options[0];
    }

    /// <summary>面板摘要文案。</summary>
    public static string Describe(int seconds) => $"{seconds} 秒";
}
