namespace JoinCode.Abstractions.State;

/// <summary>
/// Agent 状态
/// </summary>
public sealed record AgentState {
    /// <summary>
    /// Agent ID
    /// </summary>
    public AgentId AgentId { get; init; } = AgentId.Empty;

    /// <summary>
    /// Agent 名称
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Agent 类型
    /// </summary>
    public string AgentType { get; init; } = string.Empty;

    /// <summary>获取代理角色。</summary>
    public AgentRole Role { get; init; }

    /// <summary>获取执行器变体。</summary>
    public ExecutorVariant? Variant { get; init; }

    /// <summary>获取代理状态。</summary>
    public AgentStatus Status { get; init; } = AgentStatus.Idle;

    /// <summary>
    /// 当前工作目录
    /// </summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// 当前任务 ID
    /// </summary>
    public string? CurrentTaskId { get; init; }

    /// <summary>
    /// Agent 元数据
    /// </summary>
    public ImmutableHamT<string, string> Metadata { get; init; } = ImmutableHamT<string, string>.Empty;

    /// <summary>
    /// 最后活动时间
    /// </summary>
    public DateTime LastActivityAt { get; init; } = DateTime.UtcNow;
}
