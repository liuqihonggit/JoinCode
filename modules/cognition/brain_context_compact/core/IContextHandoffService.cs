namespace Core.Context.Compact;

/// <summary>
/// 上下文交接服务 — 会话活动路径与压缩管道共用的交接入口（DSG082）。
/// </summary>
public interface IContextHandoffService {
    /// <summary>
    /// 执行一次交接事件（影子记录或正式切窗）；失败/拒绝时返回回退 Legacy 的结果。
    /// </summary>
    /// <param name="request">交接请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>交接结果。</returns>
    Task<ContextHandoffOutcome> ExecuteAsync(ContextHandoffRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// 交接文档写入器 — 结构化模板生成 → 校验 8 字段完整率与 token 上限（DSG082）。
/// </summary>
public interface IContextHandoffCheckpointWriter {
    /// <summary>
    /// 生成并校验一份交接文档。
    /// </summary>
    /// <param name="request">交接请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>写入结果（含文档原文、token 数与校验结论）。</returns>
    Task<ContextHandoffCheckpointResult> WriteAsync(ContextHandoffRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// 一次上下文交接请求。
/// </summary>
public sealed class ContextHandoffRequest {
    /// <summary>会话标识。</summary>
    public required SessionId SessionId { get; init; }
    /// <summary>当前上下文占用 token（触发时的权威 usage）。</summary>
    public int TriggerTokens { get; init; }
    /// <summary>上下文窗口大小 token。</summary>
    public int ContextWindowTokens { get; init; }
    /// <summary>触发方式。</summary>
    public CompactTrigger Trigger { get; init; } = CompactTrigger.Auto;
    /// <summary>当前可见对话消息（不含系统提示词），供存档与最近消息保留使用。</summary>
    public IReadOnlyList<ApiMessage> Messages { get; init; } = [];
}

/// <summary>
/// 交接文档写入与校验结果。
/// </summary>
public sealed class ContextHandoffCheckpointResult {
    /// <summary>是否通过全部校验（8 字段完整且 token 未超限）。</summary>
    public required bool Success { get; init; }
    /// <summary>交接文档原文；失败时可能为 null。</summary>
    public string? Document { get; init; }
    /// <summary>文档估算 token 数。</summary>
    public int CheckpointTokens { get; init; }
    /// <summary>完整字段数（0-8）。</summary>
    public int FieldsComplete { get; init; }
    /// <summary>交接文档固定字段总数。</summary>
    public static int FieldsTotal => ContextHandoffFields.Names.Count;
    /// <summary>失败原因；成功时为 null。</summary>
    public string? FailureReason { get; init; }
}

/// <summary>
/// 一次上下文交接的执行结果。
/// </summary>
public sealed class ContextHandoffOutcome {
    /// <summary>本次事件的收敛状态。</summary>
    public required ContextHandoffState State { get; init; }
    /// <summary>是否回退到现有渐进式压缩链。</summary>
    public bool FallbackToLegacy { get; init; }
    /// <summary>是否已安装替换历史（正式交接成功）。</summary>
    public bool WindowSwitched { get; init; }
    /// <summary>交接事件标识（写入台账）。</summary>
    public string? HandoffId { get; init; }
    /// <summary>旧消息档案标识（写档失败/未写时为 null）。</summary>
    public string? ArchiveId { get; init; }
    /// <summary>交接文档估算 token 数。</summary>
    public int CheckpointTokens { get; init; }
    /// <summary>交接文档完整字段数。</summary>
    public int FieldsComplete { get; init; }
    /// <summary>失败/回退原因。</summary>
    public string? FallbackReason { get; init; }
    /// <summary>切窗后模型可见消息数（未切窗为 0）。</summary>
    public int PostCompactTokens { get; init; }
    /// <summary>移出当前窗口的消息数（进入档案）。</summary>
    public int MessagesRemoved { get; init; }
    /// <summary>保留在当前窗口的最近消息数。</summary>
    public int MessagesPreserved { get; init; }
}
