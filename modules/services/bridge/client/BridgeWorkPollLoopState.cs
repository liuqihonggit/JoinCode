namespace Core.Bridge;

/// <summary>轮询循环依赖 — API 客户端、选项、日志、容量唤醒、时钟与网络探测的单一持有者。</summary>
internal sealed class BridgePollDependencies {
    /// <summary>Bridge API 客户端。</summary>
    public required BridgeApiClient ApiClient { get; init; }

    /// <summary>轮询选项。</summary>
    public required BridgeWorkPollOptions Options { get; init; }

    /// <summary>日志记录器。</summary>
    public required ILogger? Logger { get; init; }

    /// <summary>容量唤醒服务。</summary>
    public required CapacityWakeService? CapacityWake { get; init; }

    /// <summary>时钟服务。</summary>
    public required IClockService Clock { get; init; }

    /// <summary>网络连通性服务。</summary>
    public required INetworkConnectivityService? NetworkService { get; init; }
}

/// <summary>轮询运行态 — 循环控制、环境/会话标识、传输实例、去重集合与错误追踪的单一持有者。</summary>
internal sealed class BridgePollRunState {
    /// <summary>循环取消源。</summary>
    public CancellationTokenSource? LoopCts { get; set; }

    /// <summary>循环任务。</summary>
    public Task? LoopTask { get; set; }

    /// <summary>是否运行中（字段以支持 Interlocked/Volatile）。</summary>
    public volatile int IsRunning;

    /// <summary>是否已异步释放（字段以支持 Interlocked）。</summary>
    public int AsyncDisposed;

    /// <summary>环境标识。</summary>
    public EnvironmentId? EnvironmentId { get; set; }

    /// <summary>环境密钥。</summary>
    public string? EnvironmentSecret { get; set; }

    /// <summary>当前会话标识。</summary>
    public SessionId? CurrentSessionId { get; set; }

    /// <summary>当前工作项标识。</summary>
    public WorkId? CurrentWorkId { get; set; }

    /// <summary>当前 ingress token。</summary>
    public string? CurrentIngressToken { get; set; }

    /// <summary>当前桥传输实例。</summary>
    public IReplBridgeTransport? CurrentTransport { get; set; }

    /// <summary>最近投递 UUID 去重集合。</summary>
    public required BoundedUUIDSet RecentPostedUUIDs { get; init; }

    /// <summary>最近入站 UUID 去重集合。</summary>
    public required BoundedUUIDSet RecentInboundUUIDs { get; init; }

    /// <summary>连续错误次数。</summary>
    public int ConsecutiveErrors { get; set; }

    /// <summary>环境重建次数。</summary>
    public int EnvironmentRecreations { get; set; }

    /// <summary>最近错误时间。</summary>
    public DateTime LastErrorTime { get; set; } = DateTime.MinValue;

    /// <summary>首次错误时间。</summary>
    public DateTime? FirstErrorTime { get; set; }

    /// <summary>传输代次。</summary>
    public int TransportGeneration;
}