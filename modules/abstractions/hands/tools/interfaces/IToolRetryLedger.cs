namespace JoinCode.Abstractions.Tools;

/// <summary>失败台账给 AI 的重试建议（DSG066 §13.3）。</summary>
/// <param name="RecentFailures">窗口内瞬态失败次数。</param>
/// <param name="RecentExhausted">窗口内重试耗尽次数。</param>
/// <param name="LastAttempts">最近一次耗尽时的尝试次数。</param>
/// <param name="LastError">最近一次失败摘要。</param>
/// <param name="Text">面向 AI 的一句话建议。</param>
public sealed record ToolRetryAdvice(
    int RecentFailures, int RecentExhausted, int LastAttempts, string? LastError, string Text);

/// <summary>
/// 工具重试失败台账（DSG066 §13.3）— 按等待目标（<c>WaitKey</c>，缺省退回工具名）记录瞬态失败 / 耗尽 / 成功，
/// 供 AI 在重发或调整 <c>_retry_max_attempts</c> 前拿到「之前失败过几次」的事实与建议。
/// <para>只保存在进程内、有界、按时间窗口过期 —— 不落库、不进 transcript。</para>
/// </summary>
public interface IToolRetryLedger {
    /// <summary>记录一次瞬态失败（本次将由托管层重试）。</summary>
    /// <param name="waitKey">等待目标键；null 时按工具名归类。</param>
    /// <param name="toolName">工具名。</param>
    /// <param name="errorCode">结构化错误码（如 EF005）。</param>
    void RecordTransientFailure(string? waitKey, string toolName, string errorCode);

    /// <summary>记录一次重试耗尽（终态失败）。</summary>
    /// <param name="waitKey">等待目标键；null 时按工具名归类。</param>
    /// <param name="toolName">工具名。</param>
    /// <param name="attempts">已尝试次数。</param>
    /// <param name="lastError">最后错误摘要。</param>
    void RecordRetryExhausted(string? waitKey, string toolName, int attempts, string lastError);

    /// <summary>记录成功 — 清掉该目标的失败账，避免旧建议误导后续调用。</summary>
    /// <param name="waitKey">等待目标键；null 时按工具名归类。</param>
    /// <param name="toolName">工具名。</param>
    void RecordSuccess(string? waitKey, string toolName);

    /// <summary>查询该目标的建议；没有窗口内的失败记录时返回 false（TryGet 模式，调用方不会漏判空）。</summary>
    /// <param name="waitKey">等待目标键；null 时按工具名归类。</param>
    /// <param name="toolName">工具名。</param>
    /// <param name="advice">命中时的建议。</param>
    /// <returns>有窗口内失败记录返回 true。</returns>
    bool TryGetAdvice(string? waitKey, string toolName, [NotNullWhen(true)] out ToolRetryAdvice? advice);
}