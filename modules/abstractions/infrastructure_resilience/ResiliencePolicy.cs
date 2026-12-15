namespace Infrastructure.Utils.Resilience;

/// <summary>
/// 韧性策略 — 组合超时、重试、熔断和健康检查配置，描述单个通讯点的完整韧性策略
/// </summary>
public sealed class ResiliencePolicy {
    /// <summary>策略名称 — 用于日志和遥测标识</summary>
    public required string Name { get; init; }

    /// <summary>总超时 — 整个操作（含重试）的最大时长，null 表示不限制</summary>
    public TimeSpan? TotalTimeout { get; init; }

    /// <summary>单次操作超时 — 单次尝试的最大时长，null 表示不限制</summary>
    public TimeSpan? OperationTimeout { get; init; }

    /// <summary>重试配置，null 表示不重试</summary>
    public RetryConfig? Retry { get; init; }

    /// <summary>熔断器配置，null 表示不启用熔断</summary>
    public CircuitBreakerConfig? CircuitBreaker { get; init; }

    /// <summary>健康检查配置，null 表示不启用健康检查</summary>
    public HealthCheckConfig? HealthCheck { get; init; }

    /// <summary>
    /// HTTP 通讯默认策略 — 总超时 60s，单次 30s，3 次重试，5 次失败熔断 30s
    /// </summary>
    /// <param name="name">策略名称</param>
    /// <returns>HTTP 默认韧性策略</returns>
    public static ResiliencePolicy HttpDefault(string name) => new() {
        Name = name,
        TotalTimeout = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.TotalTimeoutMs"),
        OperationTimeout = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.OperationTimeoutMs"),
        Retry = new RetryConfig(),
        CircuitBreaker = new CircuitBreakerConfig(),
    };

    /// <summary>
    /// LLM 通讯默认策略 — 总超时 120s，单次 30s，3 次重试（1~30s 退避），5 次失败熔断 30s
    /// </summary>
    /// <param name="name">策略名称</param>
    /// <returns>LLM 默认韧性策略</returns>
    public static ResiliencePolicy LlmDefault(string name) => new() {
        Name = name,
        TotalTimeout = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.TotalTimeout1Ms"),
        OperationTimeout = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.OperationTimeout1Ms"),
        Retry = new RetryConfig { MaxRetries = 3, BaseDelay = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.BaseDelayMs"), MaxDelay = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.MaxDelayMs") },
        CircuitBreaker = new CircuitBreakerConfig { FailureThreshold = 5, OpenDuration = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.OpenDurationMs") },
    };

    /// <summary>
    /// 子进程默认策略 — 单次 30s，5 次失败熔断 60s，5s 间隔健康检查（3 次失败阈值）
    /// </summary>
    /// <param name="name">策略名称</param>
    /// <returns>子进程默认韧性策略</returns>
    public static ResiliencePolicy SubprocessDefault(string name) => new() {
        Name = name,
        OperationTimeout = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.OperationTimeout2Ms"),
        CircuitBreaker = new CircuitBreakerConfig { FailureThreshold = 5, OpenDuration = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.OpenDuration1Ms") },
        HealthCheck = new HealthCheckConfig { Interval = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.IntervalMs"), Timeout = FeatureFlagCatalog.GetTimeSpan("ResiliencePolicy.TimeoutMs"), FailureThreshold = 3 },
    };
}
