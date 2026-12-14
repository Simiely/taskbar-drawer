#nullable enable
namespace TaskbarDrawer.Core.Threading;

/// <summary>
/// 内核需要的「在 UI 线程上按间隔重复触发」能力。
///
/// 为什么是接口而不是直接用 WPF 的 DispatcherTimer：内核不该依赖任何 UI 框架类型
/// （依赖规则：源码依赖只能向内），而且 DispatcherTimer 需要 STA 线程 + 消息循环才能在
/// 单元测试里跑，直接使用会让这些类几乎无法测试。实现放在 Platform 层，由组合根注入。
/// </summary>
public interface IUiDispatcher
{
    /// <summary>
    /// 创建一个跑在 UI 线程上的定时器。<paramref name="interval"/> 到点触发一次，
    /// 语义与 DispatcherTimer 一致：<see cref="IUiTimer.Start"/> 会重置计时，需要重复触发就重复 Start。
    /// </summary>
    IUiTimer CreateTimer(TimeSpan interval, Action onTick);
}

/// <summary>UI 线程定时器的句柄：只需 Start / Stop / IsEnabled，够内核用。</summary>
public interface IUiTimer : IDisposable
{
    /// <summary>是否正在计时（内核用它避免重复启动）。</summary>
    bool IsEnabled { get; }

    void Start();
    void Stop();
}
