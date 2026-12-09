namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流步骤定义 — 描述单个步骤的类型、参数、依赖与失败处理策略。
/// </summary>
public sealed partial class WorkflowStep {
    /// <summary>步骤唯一标识。</summary>
    public required string StepId { get; init; }
    /// <summary>步骤显示名称。</summary>
    public required string Name { get; init; }
    /// <summary>步骤描述,可选。</summary>
    public string? Description { get; init; }
    /// <summary>依赖的步骤标识列表,DAG 模式下用于拓扑排序。</summary>
    public List<string> DependsOn { get; init; } = [];
    /// <summary>步骤参数字典,键为参数名,值为 JSON 元素。</summary>
    public Dictionary<string, JsonElement> Parameters { get; init; } = [];
    /// <summary>步骤类型 — 工具调用、Agent 任务、子工作流或条件判断。</summary>
    public WorkflowStepType StepType { get; init; }
    /// <summary>工具名称,StepType 为 ToolCall 时必填。</summary>
    public string? ToolName { get; init; }
    /// <summary>Agent 类型标识,StepType 为 AgentTask 时使用。</summary>
    public string? AgentType { get; init; }
    /// <summary>Agent 角色,默认 Executor。</summary>
    public AgentRole Role { get; init; } = AgentRole.Executor;
    /// <summary>执行器变体,可选,用于细分 Agent 执行策略。</summary>
    public ExecutorVariant? Variant { get; init; }
    /// <summary>步骤失败时的处理策略,默认 Stop。</summary>
    public WorkflowStepOnFailure OnFailure { get; init; } = WorkflowStepOnFailure.Stop;
    /// <summary>最大重试次数,OnFailure 为 Retry 时生效,默认 3。</summary>
    public int? MaxRetries { get; init; }
}
