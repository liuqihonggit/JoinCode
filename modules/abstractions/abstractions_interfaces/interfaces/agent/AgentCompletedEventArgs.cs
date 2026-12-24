namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理完成事件参数
/// </summary>
public sealed class AgentCompletedEventArgs : EventArgs {
    /// <summary>获取代理标识。</summary>
    public required AgentId AgentId { get; init; }
    /// <summary>获取代理完成状态。</summary>
    public required AgentStatus Status { get; init; }
    /// <summary>获取代理描述。</summary>
    public required string Description { get; init; }
    /// <summary>获取代理输出。</summary>
    public string? Output { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? Error { get; init; }
    /// <summary>获取执行耗时（毫秒）。</summary>
    public long? ExecutionTimeMs { get; init; }
    /// <summary>获取代理角色。</summary>
    public AgentRole Role { get; init; }
    /// <summary>获取执行器变体。</summary>
    public ExecutorVariant? Variant { get; init; }
    /// <summary>获取工具使用标识。</summary>
    public ToolUseId? ToolUseId { get; init; }
    /// <summary>获取工作树路径。</summary>
    public string? WorktreePath { get; init; }
    /// <summary>获取工作树分支。</summary>
    public string? WorktreeBranch { get; init; }
    /// <summary>获取工具使用次数。</summary>
    public int? ToolUseCount { get; init; }
    /// <summary>获取 Token 总数。</summary>
    public long? TokenCount { get; init; }
}
