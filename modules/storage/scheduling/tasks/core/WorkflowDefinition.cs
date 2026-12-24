namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流定义 — 描述一个工作流的标识、步骤集合、执行模式与变量。
/// </summary>
public sealed partial class WorkflowDefinition {
    /// <summary>工作流唯一标识。</summary>
    public required WorkflowId WorkflowId { get; init; }
    /// <summary>工作流步骤列表,按声明顺序或依赖关系执行。</summary>
    public required List<WorkflowStep> Steps { get; init; }
    /// <summary>执行模式 — 顺序、并行或 DAG 拓扑排序,默认 Sequential。</summary>
    public WorkflowExecutionMode ExecutionMode { get; init; } = WorkflowExecutionMode.Sequential;
    /// <summary>工作流级变量字典,供步骤间共享数据。</summary>
    public Dictionary<string, string> Variables { get; init; } = [];
}
