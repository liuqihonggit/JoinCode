namespace Tools.Handlers;

/// <summary>
/// 托管层重试策略的默认实现（DSG064 D2）。
/// <para>
/// 总开关 <c>JCC_TOOL_TRANSIENT_RETRY</c>（<see cref="JccFeatureFlags.ToolTransientRetryEnabled"/>）关闭即完全不重试，退回现状；
/// 次数 / 退避 / 总时限来自 <c>resources/config/feature_flags/params-tools.yaml</c> 的 <c>ToolTaskRetry.*</c>。
/// </para>
/// </summary>
public sealed class ToolTaskRetryPolicy : IToolTaskRetryPolicy {
    /// <inheritdoc />
    public int MaxAttempts => Math.Max(1, FeatureFlagCatalog.GetInt("ToolTaskRetry.MaxAttempts"));

    /// <inheritdoc />
    public bool ShouldRetry(ToolTaskStartOptions options, ToolResult result) {
        if (!JccFeatureFlags.ToolTransientRetryEnabled) return false;
        if (options is null || result is null || !result.IsError) return false;
        if (!ToolErrorCodes.IsTransient(result.ErrorCode)) return false;
        return ToolExecutionPolicyDefaults.Current.ResolveByToolId(options.ToolName).Retry == ToolRetryPolicy.Transient;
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
    public bool BudgetExhausted(int attempt, TimeSpan activeElapsed) {
        if (attempt >= MaxAttempts) return true;
        var totalBudgetMs = Math.Max(0, FeatureFlagCatalog.GetInt("ToolTaskRetry.TotalBudgetMs"));
        return activeElapsed.TotalMilliseconds >= totalBudgetMs;
    }
}