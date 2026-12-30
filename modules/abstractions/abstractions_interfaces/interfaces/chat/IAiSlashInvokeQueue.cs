namespace JoinCode.Abstractions.Interfaces;

/// <summary>AI 主动斜杠命令的待执行请求（DSG084）。</summary>
public sealed class AiSlashInvokeRequest {
    /// <summary>会话标识。</summary>
    public required SessionId SessionId { get; init; }
    /// <summary>规范化后的命令名（无前导斜杠）。</summary>
    public required string Command { get; init; }
    /// <summary>命令参数原文。</summary>
    public string Arguments { get; init; } = string.Empty;
    /// <summary>入队时的实验臂标识。</summary>
    public required string Arm { get; init; }
    /// <summary>入队时间。</summary>
    public DateTimeOffset Timestamp { get; init; }
}

/// <summary>AI 主动斜杠入队结果（DSG084）。</summary>
public sealed class AiSlashEnqueueResult {
    /// <summary>是否被接受（影子或入队均为 true）。</summary>
    public bool Accepted { get; init; }
    /// <summary>是否影子模式落账（不执行）。</summary>
    public bool Shadowed { get; init; }
    /// <summary>是否已进入待执行队列。</summary>
    public bool Queued { get; init; }
    /// <summary>状态机状态名。</summary>
    public required string State { get; init; }
    /// <summary>返回给模型的结果文本。</summary>
    public required string Message { get; init; }
}

/// <summary>
/// AI 主动斜杠命令队列（DSG084）— 工具调用只入队，回合结束后由活会话消费执行，
/// 防止在工具调用栈中清空历史破坏 tool-call/result 配对。
/// </summary>
public interface IAiSlashInvokeQueue {
    /// <summary>按白名单/开关判定并登记一条 AI 斜杠请求（影子只落台账）。</summary>
    /// <param name="sessionId">当前会话标识。</param>
    /// <param name="command">命令名（可带前导斜杠）。</param>
    /// <param name="arguments">命令参数原文。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>入队结果。</returns>
    Task<AiSlashEnqueueResult> EnqueueAsync(
        SessionId sessionId,
        string command,
        string? arguments,
        CancellationToken cancellationToken = default);

    /// <summary>取出并清空指定会话的待执行请求（回合末调用，保持 FIFO）。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>待执行请求列表。</returns>
    Task<IReadOnlyList<AiSlashInvokeRequest>> DrainAsync(SessionId sessionId, CancellationToken cancellationToken = default);

    /// <summary>登记一次排队请求的执行结果（台账与诊断标签）。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="request">对应的待执行请求。</param>
    /// <param name="success">执行是否成功。</param>
    /// <param name="reason">失败原因（成功为空）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>记录任务。</returns>
    Task RecordOutcomeAsync(
        SessionId sessionId,
        AiSlashInvokeRequest request,
        bool success,
        string? reason = null,
        CancellationToken cancellationToken = default);
}
