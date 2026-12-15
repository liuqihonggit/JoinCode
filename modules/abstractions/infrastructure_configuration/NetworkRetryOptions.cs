namespace Infrastructure.Configuration;

/// <summary>
/// 网络重试统一配置 — 所有出站网络重试参数的唯一数据源
/// <para>对应 settings.json 的 "NetworkRetry" 节点</para>
/// <para>请求-响应型：通过 ToRetryConfig() 转换为 RetryConfig，注入 ResilientHttpExecutor</para>
/// <para>长连接重连型：ReconnectBaseDelay/ReconnectMaxDelay 供 SSE/SSH/Bridge 等统一取用</para>
/// </summary>
public sealed class NetworkRetryOptions {
    /// <summary>重试总预算，默认 24h，耗尽抛 NetworkRetryBudgetExhaustedException</summary>
    public TimeSpan TotalBudget { get; init; } = FeatureFlagCatalog.GetTimeSpan("NetworkRetryOptions.TotalBudgetMs");

    /// <summary>退避起始延迟，默认 2s</summary>
    public TimeSpan BaseDelay { get; init; } = FeatureFlagCatalog.GetTimeSpan("NetworkRetryOptions.BaseDelayMs");

    /// <summary>退避上限延迟，默认 30s（交互式模式），无人值守模式可用更大值</summary>
    public TimeSpan MaxDelay { get; init; } = FeatureFlagCatalog.GetTimeSpan("NetworkRetryOptions.MaxDelayMs");

    /// <summary>退避策略，默认 ExponentialWithJitter</summary>
    public string Strategy { get; init; } = "ExponentialWithJitter";

    /// <summary>抖动比例 ±，默认 0.25（±25%），防止多客户端同步重试</summary>
    public double JitterFraction { get; init; } = 0.25;

    /// <summary>网络不可用时是否暂停预算计时，默认 true</summary>
    public bool PauseBudgetOnNetworkUnavailable { get; init; } = true;

    /// <summary>无人值守模式单次延迟上限，默认 6h（对齐基准 PERSISTENT_RESET_CAP_MS）</summary>
    public TimeSpan UnattendedSingleDelayCap { get; init; } = FeatureFlagCatalog.GetTimeSpan("NetworkRetryOptions.UnattendedSingleDelayCapMs");

    /// <summary>无人值守模式心跳间隔，默认 30s（对齐基准 HEARTBEAT_INTERVAL_MS）</summary>
    public TimeSpan UnattendedHeartbeatInterval { get; init; } = FeatureFlagCatalog.GetTimeSpan("NetworkRetryOptions.UnattendedHeartbeatIntervalMs");

    /// <summary>长连接重连起始延迟，默认 2s（供 SSE/SSH/Bridge/MCP 统一取用）</summary>
    public TimeSpan ReconnectBaseDelay { get; init; } = FeatureFlagCatalog.GetTimeSpan("NetworkRetryOptions.ReconnectBaseDelayMs");

    /// <summary>长连接重连上限延迟，默认 5min</summary>
    public TimeSpan ReconnectMaxDelay { get; init; } = FeatureFlagCatalog.GetTimeSpan("NetworkRetryOptions.ReconnectMaxDelayMs");

    /// <summary>
    /// 转换为 ResilientHttpExecutor 的 RetryConfig — 请求-响应型重试配置
    /// <para>交互式模式（isUnattended=false）：不设置 TotalBudget，由 MaxRetries 驱动有限重试</para>
    /// <para>无人值守模式（isUnattended=true）：设置 TotalBudget，由预算驱动无限重试</para>
    /// </summary>
    /// <param name="isUnattended">无人值守模式 — 启用 TotalBudget + SingleDelayCap + HeartbeatInterval</param>
    public RetryConfig ToRetryConfig(bool isUnattended = false) => new() {
        TotalBudget = isUnattended ? TotalBudget : null,
        BaseDelay = BaseDelay,
        MaxDelay = MaxDelay,
        Strategy = ParseStrategy(Strategy),
        PauseBudgetOnNetworkUnavailable = PauseBudgetOnNetworkUnavailable,
        SingleDelayCap = isUnattended ? UnattendedSingleDelayCap : null,
        HeartbeatInterval = isUnattended ? UnattendedHeartbeatInterval : null,
    };

    /// <summary>
    /// 转换为长连接重连的 ExponentialBackoff 参数 — 供 SSE/SSH/Bridge/MCP 统一取用
    /// </summary>
    /// <returns>长连接指数退避参数(基础延迟 + 最大延迟)</returns>
    public ReconnectParams ToReconnectParams() => new(ReconnectBaseDelay, ReconnectMaxDelay);

    /// <summary>
    /// 创建测试用重试配置 — 共用生产的策略和开关，时间参数由调用方指定（对齐生产量级，高负载不敏感）
    /// <para>生产配置改 Strategy/PauseBudgetOnNetworkUnavailable 时，测试自动同步，避免改了生产没改测试</para>
    /// <para>建议 BaseDelay >= 100ms（高负载下 Task.Delay 偏差占比 &lt; 100%，重试次数稳定）</para>
    /// </summary>
    /// <param name="totalBudget">测试重试预算（建议 >= 2s）</param>
    /// <param name="baseDelay">测试基础延迟（建议 >= 100ms，对齐生产量级）</param>
    /// <param name="maxDelay">测试最大延迟（默认 baseDelay*5，至少 500ms）</param>
    /// <param name="isUnattended">无人值守模式 — 启用 SingleDelayCap + HeartbeatInterval</param>
    public RetryConfig ToTestRetryConfig(TimeSpan totalBudget, TimeSpan baseDelay, TimeSpan? maxDelay = null, bool isUnattended = false) => new() {
        TotalBudget = totalBudget,
        BaseDelay = baseDelay,
        MaxDelay = maxDelay ?? TimeSpan.FromMilliseconds(Math.Max(baseDelay.TotalMilliseconds * 5, 500)),
        Strategy = ParseStrategy(Strategy),
        PauseBudgetOnNetworkUnavailable = PauseBudgetOnNetworkUnavailable,
        SingleDelayCap = isUnattended ? UnattendedSingleDelayCap : null,
        HeartbeatInterval = isUnattended ? UnattendedHeartbeatInterval : null,
    };

    private static BackoffStrategy ParseStrategy(string s) => s switch {
        "Fixed" => BackoffStrategy.Fixed,
        "Linear" => BackoffStrategy.Linear,
        "Exponential" => BackoffStrategy.Exponential,
        _ => BackoffStrategy.ExponentialWithJitter,
    };
}

/// <summary>
/// 长连接重连的指数退避参数 — 基础延迟与最大延迟
/// </summary>
/// <param name="BaseDelay">初始重连延迟</param>
/// <param name="MaxDelay">重连延迟上限</param>
public sealed record ReconnectParams(TimeSpan BaseDelay, TimeSpan MaxDelay);