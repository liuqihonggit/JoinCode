namespace Core.DependencyInjection;

/// <summary>
/// 后台任务预算参数（TASK366 / TASK367）— 唯一读取点：从参数目录取原始值后过 <see cref="TimeParameterGuard"/>。
/// <para>直接使用参数目录的原始值会让负数预算把提示变成恒不触发、把宽限期变成 <c>Task.Delay</c> 异常；
/// 这里统一回退安全默认值，并把非法原因登记到错误表，由摘要注入提示 AI 修正。</para>
/// </summary>
internal static class ToolTaskBudgetConfig {
    internal const long DefaultFallbackMs = 300_000;
    internal const long ShellFallbackMs = 600_000;
    internal const long ProcessFallbackMs = 600_000;
    internal const long AgentFallbackMs = 1_800_000;
    internal const long BuildFallbackMs = 600_000;
    internal const int WarnPercentFallback = 80;
    internal const long OverrunMemoryFallbackMs = 86_400_000;

    /// <summary>托管工具任务预算（默认 5 分钟，活跃时长口径）。</summary>
    internal static readonly TimeSpan DefaultToolBudget = TimeParameterGuard.DurationMs(
        "ToolTaskBudget.DefaultMs", FeatureFlagCatalog.GetLong("ToolTaskBudget.DefaultMs"), DefaultFallbackMs);

    /// <summary>shell 后台任务预算（默认 10 分钟）。</summary>
    internal static readonly TimeSpan ShellBudget = TimeParameterGuard.DurationMs(
        "ToolTaskBudget.ShellMs", FeatureFlagCatalog.GetLong("ToolTaskBudget.ShellMs"), ShellFallbackMs);

    /// <summary>运行中进程预算（默认 10 分钟）。</summary>
    internal static readonly TimeSpan ProcessBudget = TimeParameterGuard.DurationMs(
        "ToolTaskBudget.ProcessMs", FeatureFlagCatalog.GetLong("ToolTaskBudget.ProcessMs"), ProcessFallbackMs);

    /// <summary>后台子代理预算（默认 30 分钟）。</summary>
    internal static readonly TimeSpan AgentBudget = TimeParameterGuard.DurationMs(
        "ToolTaskBudget.AgentMs", FeatureFlagCatalog.GetLong("ToolTaskBudget.AgentMs"), AgentFallbackMs);

    /// <summary>编译队列预算（默认 10 分钟）。</summary>
    internal static readonly TimeSpan BuildBudget = TimeParameterGuard.DurationMs(
        "ToolTaskBudget.BuildMs", FeatureFlagCatalog.GetLong("ToolTaskBudget.BuildMs"), BuildFallbackMs);

    /// <summary>软提示触发百分比（默认 80，合法范围 1-100）。</summary>
    internal static readonly int WarnPercent = TimeParameterGuard.Percent(
        "ToolTaskBudget.WarnPercent", FeatureFlagCatalog.GetInt("ToolTaskBudget.WarnPercent"), WarnPercentFallback);

    /// <summary>上次超预算校准预算的有效期（默认 24 小时；过期不再据上次超时抬高预算）。</summary>
    internal static readonly TimeSpan OverrunMemory = TimeParameterGuard.DurationMs(
        "ToolTaskBudget.OverrunMemoryMs", FeatureFlagCatalog.GetLong("ToolTaskBudget.OverrunMemoryMs"), OverrunMemoryFallbackMs);

    static ToolTaskBudgetConfig() {
        var errors = TimeParameterGuard.GetErrors();
        if (errors.Count > 0)
            Diag.WriteLine($"[TOOL-TASK-BUDGET] 参数非法已回退默认值：{string.Join("；", errors)}");
    }
}