
namespace TaskbarDrawer.Core;

/// <summary>
/// 系统监控采样：默认 1 秒一次，CPU / 内存 / 网速三项。
/// 采样在后台任务上执行，UI 线程只在 <see cref="Updated"/> 订阅处自行投递；
/// 首次采样只建立基线，不产出数值；任何异常只记日志，绝不影响收纳/胶囊主流程。
/// 构造函数不接收 Dispatcher：采样已移到后台线程，UI 只收快照。
/// </summary>
public sealed class SystemMetricsService : IDisposable
{
    private readonly object _gate = new();
    private readonly ISystemMetricsReader _reader;
    private readonly Func<DateTime> _now;

    private SystemMetrics _current;
    private ulong _previousIdle;
    private ulong _previousKernel;
    private ulong _previousUser;
    private ulong _previousReceived;
    private ulong _previousSent;
    private string _networkId;
    private volatile string _preferredNetworkInterface = NetworkInterfaceRules.Automatic;
    private DateTime _previousAt;
    private volatile bool _hasBaseline;
    private volatile bool _disposed;
    private DateTime _lastErrorLogAt;

    private int _intervalSeconds = 1;
    private CancellationTokenSource _cts;
    private Task _worker;

    public SystemMetricsService(ISystemMetricsReader reader, Func<DateTime> now = null)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>最近一次有效采样；还没建立基线时为全 0。</summary>
    public SystemMetrics Current
    {
        get { lock (_gate) return _current; }
    }

    public event Action<SystemMetrics> Updated;

    /// <summary>
    /// 是否已经采到第一份基线。首次采样在后台线程完成，这里只是给界面一个判断依据：
    /// 没有基线时 Current 全是 0，推给界面只会白画一遍。
    /// </summary>
    public bool HasBaseline => _hasBaseline;

    /// <summary>后台采样是否在运行。</summary>
    public bool Enabled
    {
        get => _worker != null && !_disposed;
        set
        {
            if (_disposed) return;
            if (value) Start();
            else Stop();
        }
    }

    /// <summary>刷新间隔（秒），夹在 1–10（规则见 <see cref="MonitorIntervalRules"/>）。</summary>
    public int IntervalSeconds
    {
        get => _intervalSeconds;
        set => _intervalSeconds = MonitorIntervalRules.Normalize(value);
    }

    /// <summary>
    /// 手动选择的网卡 Id；空字符串 = 自动跟随默认路由。
    /// 切换后下一轮会重建网络基线，避免拿两块网卡的累计值相减。
    /// </summary>
    public string PreferredNetworkInterface
    {
        get => _preferredNetworkInterface;
        set => _preferredNetworkInterface = value ?? NetworkInterfaceRules.Automatic;
    }

    /// <summary>建立基线并启动后台采样。</summary>
    public void Start()
    {
        if (_disposed || _worker != null) return;
        _hasBaseline = false; // 重新启动时先取一次基线，避免拿很久以前的计数器算差值
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        // 首次采样以前是在调用方（UI 线程）同步跑的，实测 374–400ms（[startup] monitor.apply，
        // 三次采样）：网卡枚举这类系统调用不该挡在启动路径上。改到后台线程先采一次，
        // 界面先用默认值，几百毫秒后由 Updated 事件推上真值。
        _worker = Task.Run(() => RunAsync(token, pollFirst: true));
    }

    private void Stop()
    {
        var cts = _cts;
        var worker = _worker;
        _cts = null;
        _worker = null;
        cts?.Cancel();
        try { worker?.Wait(TimeSpan.FromMilliseconds(200)); }
        catch { /* 退出过程不抛异常 */ }
        cts?.Dispose();
    }

    private async Task RunAsync(CancellationToken token, bool pollFirst = false)
    {
        try
        {
            if (pollFirst) Poll();
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(_intervalSeconds), token).ConfigureAwait(false);
                if (token.IsCancellationRequested) return;
                Poll();
            }
        }
        catch (OperationCanceledException) { /* 正常退出 */ }
    }

    /// <summary>采一次样；单测可直接调用，不依赖后台任务。</summary>
    public void Poll()
    {
        if (_disposed) return;
        try
        {
            var cpu = _reader.ReadCpuTimes();
            var memory = _reader.ReadMemory();
            int defaultIndex = _reader.ReadDefaultRouteInterfaceIndex();

            // 有默认路由 / 手动固定网卡时只用元数据列表；没有路由时按流量挑卡，
            // 这里才需要一份带实时字节的完整枚举。
            IReadOnlyList<NetworkInterfaceSample> interfaces =
                defaultIndex == 0 && string.IsNullOrEmpty(_preferredNetworkInterface)
                    ? _reader.ReadNetworkInterfaces()
                    : _reader.ReadNetworkInterfaceCatalog();

            var network = NetworkInterfaceRules.Pick(interfaces, defaultIndex, _preferredNetworkInterface);
            string networkId = network?.Id;
            string networkName = network?.Name ?? "";
            ulong received = 0;
            ulong sent = 0;
            if (!string.IsNullOrEmpty(networkId))
                (received, sent) = _reader.ReadNetworkBytes(networkId);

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
            // 这一轮网速归 0，只重建基线；CPU / 内存照常更新。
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

            lock (_gate) _current = metrics;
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
        Stop();
    }
}
