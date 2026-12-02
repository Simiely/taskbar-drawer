using System.Windows.Threading;

namespace TaskbarDrawer.Core;

/// <summary>
/// 系统监控采样：默认 1 秒一次，CPU / 内存 / 网速三项。
/// 首次采样只建立基线，不产出数值；任何异常只记日志，绝不影响收纳/胶囊主流程。
/// </summary>
public sealed class SystemMetricsService : IDisposable
{
    private readonly ISystemMetricsReader _reader;
    private readonly DispatcherTimer _timer;
    private readonly Func<DateTime> _now;

    private ulong _previousIdle;
    private ulong _previousKernel;
    private ulong _previousUser;
    private ulong _previousReceived;
    private ulong _previousSent;
    private string _networkId;
    private string _preferredNetworkInterface = NetworkInterfaceRules.Automatic;
    private DateTime _previousAt;
    private bool _hasBaseline;
    private bool _disposed;
    private DateTime _lastErrorLogAt;

    public SystemMetricsService(Dispatcher dispatcher, ISystemMetricsReader reader, Func<DateTime> now = null)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _now = now ?? (() => DateTime.UtcNow);
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += (_, _) => Poll();
    }

    /// <summary>最近一次有效采样；还没建立基线时为全 0。</summary>
    public SystemMetrics Current { get; private set; }

    public event Action<SystemMetrics> Updated;

    public bool Enabled
    {
        get => _timer.IsEnabled;
        set
        {
            if (_disposed) return;
            if (value) Start();
            else _timer.Stop();
        }
    }

    /// <summary>刷新间隔（秒），夹在 1–10（规则见 <see cref="MonitorIntervalRules"/>）。</summary>
    public int IntervalSeconds
    {
        get => (int)_timer.Interval.TotalSeconds;
        set => _timer.Interval = TimeSpan.FromSeconds(MonitorIntervalRules.Normalize(value));
    }

    /// <summary>
    /// 手动选择的网卡 Id；空字符串 = 自动跟随默认路由。
    /// 切换后下一轮会重建网络基线，避免拿两块网卡的累计值相减。
    /// </summary>
    public string PreferredNetworkInterface
    {
        get => _preferredNetworkInterface;
        set
        {
            string next = value ?? NetworkInterfaceRules.Automatic;
            if (string.Equals(_preferredNetworkInterface, next, StringComparison.OrdinalIgnoreCase)) return;
            _preferredNetworkInterface = next;
            _networkId = null;
        }
    }

    public void Start()
    {
        if (_disposed || _timer.IsEnabled) return;
        _hasBaseline = false; // 重新启动时先取一次基线，避免拿很久以前的计数器算差值
        Poll();
        _timer.Start();
    }

    /// <summary>采一次样；单测可直接调用，不依赖定时器。</summary>
    public void Poll()
    {
        if (_disposed) return;
        try
        {
            var cpu = _reader.ReadCpuTimes();
            var memory = _reader.ReadMemory();
            var interfaces = _reader.ReadNetworkInterfaces();
            int defaultIndex = interfaces.Count == 0 ? 0 : _reader.ReadDefaultRouteInterfaceIndex();
            var network = NetworkInterfaceRules.Pick(interfaces, defaultIndex, _preferredNetworkInterface);
            ulong received = network?.Received ?? 0;
            ulong sent = network?.Sent ?? 0;
            string networkId = network?.Id;
            string networkName = network?.Name ?? "";
            var now = _now();

            if (!_hasBaseline)
            {
                _previousIdle = cpu.Idle;
                _previousKernel = cpu.Kernel;
                _previousUser = cpu.User;
                _previousReceived = received;
                _previousSent = sent;
                _networkId = networkId;
                _previousAt = now;
                _hasBaseline = true;
                return;
            }

            double seconds = (now - _previousAt).TotalSeconds;
            // 网卡切换（手动切换 / Wi-Fi 与有线互切 / 网卡被移除）：累计计数器不是同一块网卡，
            // 这一轮网速按 0 计，只重建基线；CPU / 内存照常更新。
            bool networkChanged = !string.Equals(_networkId, networkId, StringComparison.OrdinalIgnoreCase);

            var metrics = new SystemMetrics(
                SystemMetricsMath.CpuPercent(_previousIdle, _previousKernel, _previousUser,
                    cpu.Idle, cpu.Kernel, cpu.User),
                SystemMetricsMath.MemoryPercent(memory.Total, memory.Available),
                networkChanged ? 0 : SystemMetricsMath.BytesPerSecond(_previousSent, sent, seconds),
                networkChanged ? 0 : SystemMetricsMath.BytesPerSecond(_previousReceived, received, seconds),
                networkName);

            _previousIdle = cpu.Idle;
            _previousKernel = cpu.Kernel;
            _previousUser = cpu.User;
            _previousReceived = received;
            _previousSent = sent;
            _networkId = networkId;
            _previousAt = now;

            Current = metrics;
            Updated?.Invoke(metrics);
        }
        catch (Exception ex)
        {
            // 计数器读失败（网卡驱动异常 / 系统恢复中）：这一秒跳过，别让监控拖垮主程序。
            // 按分钟限流：持续失败 1 小时也只有 60 行，不会把日志刷爆。
            var now = _now();
            if ((now - _lastErrorLogAt).TotalSeconds >= 60)
            {
                _lastErrorLogAt = now;
                Diagnostics.Write("system metrics", ex);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
    }
}
