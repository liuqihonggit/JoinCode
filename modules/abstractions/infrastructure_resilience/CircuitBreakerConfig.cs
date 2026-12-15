namespace Infrastructure.Utils.Resilience;

/// <summary>
/// 熔断器配置 — 控制失败阈值、开启时长和半开探测数
/// </summary>
public sealed class CircuitBreakerConfig {
    /// <summary>连续失败阈值，达到后熔断器开启，默认 5</summary>
    public int FailureThreshold { get; init; } = 5;

    /// <summary>熔断器开启持续时间，超时后进入半开状态，默认 30 秒</summary>
    public TimeSpan OpenDuration { get; init; } = FeatureFlagCatalog.GetTimeSpan("CircuitBreakerConfig.OpenDurationMs");

    /// <summary>半开状态最大探测请求数，默认 1</summary>
    public int HalfOpenMaxProbe { get; init; } = 1;

    /// <summary>默认熔断器配置实例</summary>
    internal static readonly CircuitBreakerConfig Default = new();
}
