namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 正在运行的代理信息
/// </summary>
public sealed record RunningAgentInfo {
    /// <summary>获取代理标识。</summary>
    public required string Id { get; init; }
    /// <summary>获取代理描述。</summary>
    public required string Description { get; init; }
    /// <summary>获取代理角色。</summary>
    public AgentRole Role { get; init; }
    /// <summary>获取执行器变体。</summary>
    public ExecutorVariant? Variant { get; init; }
    /// <summary>获取启动时间。</summary>
    public DateTime? StartedAt { get; init; }
    /// <summary>获取显示名称。</summary>
    public string? DisplayName { get; init; }
    /// <summary>获取颜色十六进制值。</summary>
    public string? ColorHex { get; init; }
    /// <summary>获取旋转动词。</summary>
    public string? SpinnerVerb { get; init; }
    /// <summary>获取代理状态。</summary>
    public AgentStatus State { get; init; }
    /// <summary>获取 Token 总数。</summary>
    public long TokenCount { get; init; }
    /// <summary>获取工具使用次数。</summary>
    public int ToolUseCount { get; init; }
    /// <summary>获取活动历史快照（按时间顺序，最多 200 条）。</summary>
    public IReadOnlyList<AgentActivityEntry> Activities { get; init; } = Array.Empty<AgentActivityEntry>();
    /// <summary>获取最后一条活动文本（无活动为 null）。</summary>
    public string? LastActivityText { get; init; }
    /// <summary>获取最终输出（完成时填充，运行中为 null）。</summary>
    public string? FinalOutput { get; init; }
    /// <summary>获取是否成功（完成时填充，运行中为 null）。</summary>
    public bool? IsSuccess { get; init; }
    /// <summary>获取执行时长毫秒（完成时填充，运行中为 null）。</summary>
    public long? ExecutionTimeMs { get; init; }
}
