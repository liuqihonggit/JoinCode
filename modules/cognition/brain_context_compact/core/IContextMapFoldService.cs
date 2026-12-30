namespace Core.Context.Compact;

/// <summary>MapReduce 上下文折叠请求（DSG084）。</summary>
public sealed class ContextMapFoldRequest {
    /// <summary>会话标识。</summary>
    public required SessionId SessionId { get; init; }
    /// <summary>触发时的上下文占用 token。</summary>
    public int TriggerTokens { get; init; }
    /// <summary>上下文窗口 token 上限。</summary>
    public int ContextWindowTokens { get; init; }
    /// <summary>触发方式。</summary>
    public CompactTrigger Trigger { get; init; }
    /// <summary>当前完整历史（含 System 前缀；服务内按压缩规则取非 System 消息）。</summary>
    public IReadOnlyList<ApiMessage> Messages { get; init; } = [];
    /// <summary>可选结构化压缩提案（DSG085；目标/重点/保护锚点拼入 map/reduce 提示词）。</summary>
    public CompactionProposal? Proposal { get; init; }
}

/// <summary>MapReduce 上下文折叠结果（DSG084）。</summary>
public sealed class ContextMapFoldOutcome {
    /// <summary>是否已切换窗口（正式臂成功）。</summary>
    public bool WindowSwitched { get; init; }
    /// <summary>影子模式是否已写索引与台账（历史未动，调用方继续 Legacy）。</summary>
    public bool ShadowRecorded { get; init; }
    /// <summary>根节点标识。</summary>
    public RootMapId RootMapId { get; init; } = RootMapId.Empty;
    /// <summary>chunk 节点数。</summary>
    public int ChunkCount { get; init; }
    /// <summary>被移出窗口并进入 map 节点的消息数。</summary>
    public int MessagesRemoved { get; init; }
    /// <summary>新窗口保留的最近完整消息数。</summary>
    public int MessagesPreserved { get; init; }
    /// <summary>切换后估算 token 数。</summary>
    public int PostCompactTokens { get; init; }
    /// <summary>回退/影子原因（成功为空）。</summary>
    public string? FallbackReason { get; init; }
}

/// <summary>
/// MapReduce 上下文折叠唯一编排入口（DSG084）— 自动阈值、手动 /compact、AI 排队斜杠触发共用。
/// </summary>
public interface IContextMapFoldService {
    /// <summary>构造期快照的模式。</summary>
    ContextMapFoldMode Mode { get; }

    /// <summary>执行一次分块 map → reduce → 索引落盘 →（正式臂）窗口切换；任何失败 fail-safe 回退 Legacy。</summary>
    /// <param name="request">折叠请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>折叠结果。</returns>
    Task<ContextMapFoldOutcome> ExecuteAsync(ContextMapFoldRequest request, CancellationToken cancellationToken = default);
}
