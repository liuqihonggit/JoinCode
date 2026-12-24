namespace JoinCode.Abstractions.State;

/// <summary>
/// 任务状态
/// </summary>
public sealed record TaskState {
    /// <summary>
    /// 任务 ID
    /// </summary>
    public TaskId TaskId { get; init; } = JoinCode.Abstractions.Ids.TaskId.Empty;

    /// <summary>
    /// 任务名称
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// 任务描述
    /// </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 任务状态
    /// </summary>
    public TaskExecutionStatus Status { get; init; } = TaskExecutionStatus.Pending;

    /// <summary>
    /// 所属 Agent ID
    /// </summary>
    public AgentId? AgentId { get; init; }

    /// <summary>
    /// 父任务 ID
    /// </summary>
    public string? ParentTaskId { get; init; }

    /// <summary>
    /// 子任务 ID 列表
    /// </summary>
    public ImmutableList<string> SubTaskIds { get; init; } = ImmutableList<string>.Empty;

    /// <summary>
    /// 进度百分比 (0-100)
    /// </summary>
    public int Progress { get; init; }

    /// <summary>
    /// 任务结果
    /// </summary>
    public string? Result { get; init; }

    /// <summary>
    /// 错误信息
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// 开始时间
    /// </summary>
    public DateTime? StartedAt { get; init; }

    /// <summary>
    /// 完成时间
    /// </summary>
    public DateTime? CompletedAt { get; init; }

    /// <summary>
    /// 任务元数据
    /// </summary>
    public ImmutableHamT<string, string> Metadata { get; init; } = ImmutableHamT<string, string>.Empty;
}
