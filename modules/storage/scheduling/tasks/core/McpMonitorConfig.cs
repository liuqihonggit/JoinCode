namespace Core.Scheduling.Tasks;

/// <summary>
/// MCP 监控配置 — 描述监控的服务器名、轮询间隔、事件过滤与重连策略。
/// </summary>
public sealed partial class McpMonitorConfig {
    /// <summary>目标 MCP 服务器名称。</summary>
    public required string ServerName { get; init; }
    /// <summary>事件过滤器列表,为空表示接收所有事件。</summary>
    public List<string> EventFilters { get; init; } = [];
    /// <summary>轮询间隔,默认 5 秒。</summary>
    public TimeSpan PollInterval { get; init; } = FeatureFlagCatalog.GetTimeSpan("McpMonitorConfig.PollIntervalMs");
    /// <summary>最大事件数,达到上限后停止上报,默认 100。</summary>
    public int MaxEvents { get; init; } = 100;
    /// <summary>是否自动重连,默认 true。</summary>
    public bool AutoReconnect { get; init; } = true;

    private volatile FrozenSet<string> _eventFilterSet = FrozenSet<string>.Empty;
    /// <summary>
    /// 事件过滤器集合 — 延迟初始化的 FrozenSet,供 O(1) 查询。
    /// <para>首次访问原子初始化:volatile 保证可见性,Interlocked.CompareExchange 保证只构建一次。</para>
    /// </summary>
    public FrozenSet<string> EventFilterSet {
        get {
            var current = _eventFilterSet;
            if (current.Count > 0 || EventFilters.Count == 0) return current;
            var built = EventFilters.ToFrozenSet();
            Interlocked.CompareExchange(ref _eventFilterSet, built, current);
            return _eventFilterSet;
        }
    }
}
