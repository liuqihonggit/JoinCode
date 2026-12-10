namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理信息
/// </summary>
public sealed record AgentInfo {
    /// <summary>获取代理标识。</summary>
    public required string Id { get; init; }
    /// <summary>获取代理描述。</summary>
    public required string Description { get; init; }
    /// <summary>获取代理角色。</summary>
    public AgentRole Role { get; init; }
    /// <summary>获取执行器变体。</summary>
    public ExecutorVariant? Variant { get; init; }
    /// <summary>获取或设置代理状态。</summary>
    public AgentStatus Status { get; init; } = AgentStatus.Pending;
    /// <summary>获取隔离模式。</summary>
    public AgentIsolationMode IsolationMode { get; init; } = AgentIsolationMode.None;
    /// <summary>获取启动时间。</summary>
    public DateTime? StartedAt { get; init; }
    /// <summary>获取完成时间。</summary>
    public DateTime? CompletedAt { get; init; }
    /// <summary>获取代理输出。</summary>
    public string? Output { get; init; }
}
