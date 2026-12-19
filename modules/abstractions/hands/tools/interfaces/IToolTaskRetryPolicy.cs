namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 托管层重试策略（DSG066 D2）— 单个工具任务遇到「结构化瞬态失败」后是否重试、退避多久、预算是否耗尽。
/// <para>
/// 只对显式声明 <c>retry: transient</c> 的只读幂等工具生效；写入 / 未知副作用 / MCP 外部工具永不自动重试。
/// 每次调用可通过协议控制键覆盖（<see cref="ToolTaskStartOptions.Retry"/>：<c>_retry</c> / <c>_retry_max_attempts</c>）。
/// 默认实现读特性开关与 yaml 参数，装配点走 <c>resources/composition/services/*.yaml</c>（ADR 0180）。
/// </para>
/// </summary>
public interface IToolTaskRetryPolicy {
    /// <summary>默认最大尝试次数（含首次）；用于进度文案「第 N/M 次重试」。</summary>
    int MaxAttempts { get; }

    /// <summary>
    /// 本次调用实际生效的最大尝试次数（含首次）：1 = 本次不自动重试。
    /// <para>考虑总开关、工具是否声明 <c>retry: transient</c>、以及本次调用的 <see cref="ToolTaskStartOptions.Retry"/> 覆盖。</para>
    /// </summary>
    /// <param name="options">任务启动上下文（取工具名与本次重试覆盖）。</param>
    /// <returns>最大尝试次数（≥1）。</returns>
    int EffectiveMaxAttempts(ToolTaskStartOptions options);

    /// <summary>
    /// 是否应重试：总开关开启、本次未被 <c>_retry="none"</c> 关闭、结果带结构化瞬态错误码（<see cref="ToolErrorCodes.IsTransient"/>）、
    /// 且该工具在 <c>tool_execution.yaml</c> 显式声明 <see cref="ToolRetryPolicy.Transient"/>。
    /// </summary>
    /// <param name="options">任务启动上下文（取工具名与本次重试覆盖）。</param>
    /// <param name="result">本次尝试的结果。</param>
    /// <returns>应重试返回 true。</returns>
    bool ShouldRetry(ToolTaskStartOptions options, ToolResult result);

    /// <summary>第 <paramref name="attempt"/> 次尝试失败后的退避时长（指数退避，封顶 MaxDelay）。</summary>
    /// <param name="attempt">刚失败的尝试序号（首次 = 1）。</param>
    TimeSpan NextDelay(int attempt);

    /// <summary>次数或活跃总时限是否已耗尽（耗尽即终态，文案说明重试次数）。</summary>
    /// <param name="options">任务启动上下文（取本次生效的最大尝试次数）。</param>
    /// <param name="attempt">刚失败的尝试序号（首次 = 1）。</param>
    /// <param name="activeElapsed">本任务已消耗的活跃时长。</param>
    bool BudgetExhausted(ToolTaskStartOptions options, int attempt, TimeSpan activeElapsed);
}