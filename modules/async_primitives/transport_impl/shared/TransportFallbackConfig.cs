namespace JoinCode.Transport;

/// <summary>
/// 传输回退配置 — 控制传输层故障转移、健康检查和熔断器的参数
/// </summary>
public sealed class TransportFallbackConfig {
    /// <summary>连接超时时间，默认 5 秒</summary>
    public Duration ConnectTimeout { get; init; } = Duration.FromMilliseconds(5000);

    /// <summary>健康检查超时时间，默认 2 秒</summary>
    public Duration HealthCheckTimeout { get; init; } = Duration.FromMilliseconds(2000);

    /// <summary>链式回退总超时时间，默认 30 秒</summary>
    public Duration ChainTimeout { get; init; } = Duration.FromMilliseconds(30000);

    /// <summary>是否启用传输回退，默认 true</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>是否启用健康检查，默认 true</summary>
    public bool HealthCheckEnabled { get; init; } = true;

    /// <summary>是否启用熔断器，默认 true</summary>
    public bool CircuitBreakerEnabled { get; init; } = true;

    /// <summary>熔断器失败阈值（连续失败次数），默认 3</summary>
    public int CircuitBreakerFailureThreshold { get; init; } = 3;

    /// <summary>熔断器冷却时间，默认 30 秒</summary>
    public Duration CircuitBreakerCoolDown { get; init; } = Duration.FromMilliseconds(30000);

    /// <summary>
    /// 从环境变量创建配置实例
    /// 读取 JCC_TRANSPORT_FALLBACK、JCC_TRANSPORT_CIRCUIT_BREAKER、JCC_TRANSPORT_CONNECT_TIMEOUT_MS 等环境变量
    /// </summary>
    /// <returns>从环境变量填充的配置实例</returns>
    public static TransportFallbackConfig FromEnvironment() {
        var envDisable = Environment.GetEnvironmentVariable(JccEnvVar.TransportFallback.ToValue());
        var envCircuitDisable = Environment.GetEnvironmentVariable(JccEnvVar.TransportCircuitBreaker.ToValue());
        var envTimeout = Environment.GetEnvironmentVariable(JccEnvVar.TransportConnectTimeoutMs.ToValue());
        var envChainTimeout = Environment.GetEnvironmentVariable(JccEnvVar.TransportChainTimeoutMs.ToValue());
        var envHealthCheck = Environment.GetEnvironmentVariable(JccEnvVar.TransportHealthCheck.ToValue());
        var envCbThreshold = Environment.GetEnvironmentVariable(JccEnvVar.TransportCbThreshold.ToValue());
        var envCbCooldown = Environment.GetEnvironmentVariable(JccEnvVar.TransportCbCooldownMs.ToValue());

        return new TransportFallbackConfig {
            Enabled = envDisable != "0",
            CircuitBreakerEnabled = envCircuitDisable != "0",
            HealthCheckEnabled = envHealthCheck != "0",
            ConnectTimeout = Duration.FromMilliseconds(ParseInt(envTimeout, 5000)),
            ChainTimeout = Duration.FromMilliseconds(ParseInt(envChainTimeout, 30000)),
            CircuitBreakerFailureThreshold = ParseInt(envCbThreshold, 3),
            CircuitBreakerCoolDown = Duration.FromMilliseconds(ParseInt(envCbCooldown, 30000)),
        };
    }

    private static int ParseInt(string? value, int defaultValue) =>
        value is not null && int.TryParse(value, out var result) && result > 0
            ? result
            : defaultValue;
}
