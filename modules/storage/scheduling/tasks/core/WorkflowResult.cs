namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流执行结果 — 包含最终状态、各步骤产物与耗时。
/// </summary>
public sealed partial class WorkflowResult {
    /// <summary>工作流唯一标识。</summary>
    public required WorkflowId WorkflowId { get; init; }
    /// <summary>工作流最终执行状态。</summary>
    public required TaskExecutionStatus Status { get; init; }
    /// <summary>各步骤结果字典,键为步骤标识,值为 JSON 元素。</summary>
    public Dictionary<string, JsonElement> StepResults { get; init; } = new();
    /// <summary>错误信息,失败时填充。</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>工作流总耗时。</summary>
    public TimeSpan Duration { get; init; }
}
