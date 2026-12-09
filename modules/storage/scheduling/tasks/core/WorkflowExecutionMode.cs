namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流执行模式枚举。
/// </summary>
public enum WorkflowExecutionMode {
    /// <summary>顺序执行 — 按声明顺序依次执行步骤。</summary>
    [EnumValue("sequential")] Sequential,
    /// <summary>并行执行 — 所有步骤同时执行。</summary>
    [EnumValue("parallel")] Parallel,
    /// <summary>DAG 执行 — 按依赖关系拓扑分层并行执行。</summary>
    [EnumValue("dag")] Dag
}
