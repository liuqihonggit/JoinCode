namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流步骤类型枚举。
/// </summary>
public enum WorkflowStepType {
    /// <summary>工具调用步骤。</summary>
    [EnumValue("toolCall")]
    ToolCall,
    /// <summary>Agent 任务步骤。</summary>
    [EnumValue("agentTask")]
    AgentTask,
    /// <summary>子工作流步骤。</summary>
    [EnumValue("subWorkflow")]
    SubWorkflow,
    /// <summary>条件判断步骤。</summary>
    [EnumValue("conditional")]
    [EnumValue("conditional")]
    Conditional,
}
