namespace Core.Bridge;

/// <summary>BridgeMain 服务 — 日志/文件/时钟/遥测/API/追踪/退避/指针/管道与协作器的单一持有者。</summary>
internal sealed class BridgeMainServices {
    /// <summary>Logger 组件。</summary>
    public ILogger? Logger { get; init; }
    /// <summary>Fs 组件。</summary>
    public required IFileSystem Fs { get; init; }
    /// <summary>Clock 组件。</summary>
    public required IClockService Clock { get; init; }
    /// <summary>Telemetry 组件。</summary>
    public ITelemetryService? Telemetry { get; init; }
    /// <summary>NetworkService 组件。</summary>
    public INetworkConnectivityService? NetworkService { get; init; }
    /// <summary>WorkApi 组件。</summary>
    public required BridgeWorkApiClient WorkApi { get; init; }
    /// <summary>Tracker 组件。</summary>
    public required BridgeSessionTracker Tracker { get; init; }
    /// <summary>PendingCleanups 组件。</summary>
    public required ConcurrentDictionary<Task, byte> PendingCleanups { get; init; }
    /// <summary>Backoff 组件。</summary>
    public required BridgeBackoffStrategy Backoff { get; init; }
    /// <summary>PointerManager 组件。</summary>
    public required BridgePointerManager PointerManager { get; init; }
    /// <summary>HandleWorkPipeline 组件。</summary>
    public MiddlewarePipeline<HandleWorkContext>? HandleWorkPipeline { get; init; }
    /// <summary>ShutdownPipeline 组件。</summary>
    public MiddlewarePipeline<ShutdownContext>? ShutdownPipeline { get; init; }
    /// <summary>RunPipeline 组件。</summary>
    public MiddlewarePipeline<BridgeRunContext>? RunPipeline { get; init; }
    /// <summary>ShutdownHandler 组件。</summary>
    public required BridgeShutdownHandler ShutdownHandler { get; init; }
    /// <summary>EnvironmentRegistrar 组件。</summary>
    public required BridgeEnvironmentRegistrar EnvironmentRegistrar { get; init; }
    /// <summary>LoopRunner 组件。</summary>
    public required BridgeLoopRunner LoopRunner { get; init; }
    /// <summary>WorkHandler 组件。</summary>
    public required BridgeWorkHandler WorkHandler { get; init; }
    /// <summary>SessionMonitor 组件。</summary>
    public required BridgeSessionMonitor SessionMonitor { get; init; }
    /// <summary>RunOrchestrator 组件。</summary>
    public required BridgeRunOrchestrator RunOrchestrator { get; init; }
}

/// <summary>BridgeMain 运行态 — 循环控制/退避/关闭/恢复标记。</summary>
internal sealed class BridgeMainRunState {
    /// <summary>LoopCts 组件。</summary>
    public CancellationTokenSource? LoopCts { get; set; }
    /// <summary>LoopTask 组件。</summary>
    public Task? LoopTask { get; set; }
    /// <summary>AsyncDisposed 组件。</summary>
    public int AsyncDisposed;
    /// <summary>IsShuttingDown 组件。</summary>
    public int IsShuttingDown;
    /// <summary>IsResuming 组件。</summary>
    public bool IsResuming { get; set; }
    /// <summary>FatalExit 组件。</summary>
    public bool FatalExit { get; set; }
    /// <summary>TokenRefresh 组件。</summary>
    public BridgeTokenRefreshScheduler? TokenRefresh { get; set; }
    /// <summary>LoopStartTime 组件。</summary>
    public DateTime LoopStartTime { get; set; }
}
