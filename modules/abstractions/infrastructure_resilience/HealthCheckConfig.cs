namespace Infrastructure.Utils.Resilience;

/// <summary>
/// 健康检查配置 — 控制检查间隔、超时、失败阈值和不健康处置动作
/// </summary>
public sealed class HealthCheckConfig {
    /// <summary>健康检查间隔，默认 10 秒</summary>
    public TimeSpan Interval { get; init; } = FeatureFlagCatalog.GetTimeSpan("HealthCheckConfig.IntervalMs");

    /// <summary>单次健康检查超时，默认 5 秒</summary>
    public TimeSpan Timeout { get; init; } = FeatureFlagCatalog.GetTimeSpan("HealthCheckConfig.TimeoutMs");

    /// <summary>连续失败阈值，达到后触发不健康事件，默认 3</summary>
    public int FailureThreshold { get; init; } = 3;

    /// <summary>不健康处置动作，默认杀死并重启</summary>
    public UnhealthyAction Action { get; init; } = UnhealthyAction.KillAndRestart;

    /// <summary>默认健康检查配置实例</summary>
    internal static readonly HealthCheckConfig Default = new();
}
