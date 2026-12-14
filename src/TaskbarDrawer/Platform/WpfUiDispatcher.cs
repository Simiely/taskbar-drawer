#nullable enable
using System.Windows.Threading;
using TaskbarDrawer.Core.Threading;

namespace TaskbarDrawer.Platform;

/// <summary>WPF 适配器：把内核的 IUiDispatcher 接到 DispatcherTimer 上。</summary>
public sealed class WpfUiDispatcher : IUiDispatcher
{
    private readonly Dispatcher _dispatcher;

    public WpfUiDispatcher(Dispatcher dispatcher)
        => _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    public IUiTimer CreateTimer(TimeSpan interval, Action onTick)
        => new WpfUiTimer(_dispatcher, interval, onTick);

    private sealed class WpfUiTimer : IUiTimer
    {
        private readonly DispatcherTimer _timer;

        public WpfUiTimer(Dispatcher dispatcher, TimeSpan interval, Action onTick)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = interval };
            _timer.Tick += (_, _) => onTick();
        }

        // DispatcherTimer 每次 Start 都从头计时，正好对上内核要的「重置计时」语义。
        public bool IsEnabled => _timer.IsEnabled;
        public void Start() => _timer.Start();
        public void Stop() => _timer.Stop();
        public void Dispose() => _timer.Stop();
    }
}
