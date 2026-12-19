namespace Tools.Handlers;

/// <summary>
/// 托管层重试策略的默认实现（DSG064 D2）。
/// <para>
/// 总开关 <c>JCC_TOOL_TRANSIENT_RETRY</c>（<see cref="JccFeatureFlags.ToolTransientRetryEnabled"/>）关闭即完全不重试，退回现状；
/// 次数 / 退避 / 总时限来自 <c>resources/config/feature_flags/params-tools.yaml</c> 的 <c>ToolTaskRetry.*</c>。
/// 每次调用的覆盖（<c>_retry="none"</c> / <c>_retry_max_attempts=N</c>）在这里统一生效（DSG064 工具调用协议 v1）。
/// </para>
/// </summary>
public sealed class ToolTaskRetryPolicy : IToolTaskRetryPolicy {
    /// <inheritdoc />
    public int MaxAttempts => Math.Max(1, FeatureFlagCatalog.GetInt("ToolTaskRetry.MaxAttempts"));

    /// <summary>协议控制键允许的最大尝试次数上限 — 防止一次调用把总时限拉到不可控。</summary>
    private static int MaxOverrideAttempts => Math.Max(1, FeatureFlagCatalog.GetInt("ToolTaskRetry.MaxOverrideAttempts"));

    /// <inheritdoc />
    public int EffectiveMaxAttempts(ToolTaskStartOptions options) {
        if (!JccFeatureFlags.ToolTransientRetryEnabled || options is null) return 1;
        if (!IsTransientDeclared(options.ToolName)) return 1;
        if (options.Retry?.EffectiveMaxAttempts is int overridden)
            return Math.Clamp(overridden, 1, MaxOverrideAttempts);
        return Math.Clamp(MaxAttempts, 1, MaxOverrideAttempts);
    }

    /// <inheritdoc />
    public bool ShouldRetry(ToolTaskStartOptions options, ToolResult result) {
        if (!JccFeatureFlags.ToolTransientRetryEnabled) return false;
        if (options is null || result is null || !result.IsError) return false;
        if (options.Retry?.Disabled == true) return false;
        if (!ToolErrorCodes.IsTransient(result.ErrorCode)) return false;
        return IsTransientDeclared(options.ToolName);
    }

    /// <inheritdoc />
    public TimeSpan NextDelay(int attempt) {
        var baseDelayMs = Math.Max(0, FeatureFlagCatalog.GetInt("ToolTaskRetry.BaseDelayMs"));
        var maxDelayMs = Math.Max(0, FeatureFlagCatalog.GetInt("ToolTaskRetry.MaxDelayMs"));
        var exponent = Math.Clamp(attempt - 1, 0, 30);
        var delayMs = Math.Min(baseDelayMs * Math.Pow(2, exponent), maxDelayMs);
        return TimeSpan.FromMilliseconds(delayMs);
    }

    /// <inheritdoc />
    public bool BudgetExhausted(ToolTaskStartOptions options, int attempt, TimeSpan activeElapsed) {
        if (attempt >= EffectiveMaxAttempts(options)) return true;
        var totalBudgetMs = Math.Max(0, FeatureFlagCatalog.GetInt("ToolTaskRetry.TotalBudgetMs"));
        return activeElapsed.TotalMilliseconds >= totalBudgetMs;
    }

    private static bool IsTransientDeclared(string? toolName) =>
        !string.IsNullOrWhiteSpace(toolName)
        && ToolExecutionPolicyDefaults.Current.ResolveByToolId(toolName).Retry == ToolRetryPolicy.Transient;
}