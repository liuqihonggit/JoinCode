namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流状态快照 — 描述工作流当前执行进度与各步骤状态。
/// </summary>
public sealed partial class WorkflowStatus {
    /// <summary>工作流唯一标识。</summary>
    public required WorkflowId WorkflowId { get; init; }
    /// <summary>工作流当前执行状态。</summary>
    public required TaskExecutionStatus State { get; init; }
    /// <summary>各步骤状态字典,键为步骤标识。</summary>
    public Dictionary<string, StepStatus> StepStatuses { get; init; } = new();
    /// <summary>已完成(含跳过)的步骤数。</summary>
    public int CompletedSteps { get; init; }
    /// <summary>总步骤数。</summary>
    public int TotalSteps { get; init; }
}
