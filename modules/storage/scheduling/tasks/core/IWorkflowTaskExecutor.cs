namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流任务执行器接口 — 提供工作流的执行、状态查询与取消能力。
/// </summary>
public interface IWorkflowTaskExecutor {
    /// <summary>
    /// 异步执行指定工作流定义。
    /// </summary>
    /// <param name="definition">工作流定义,包含步骤列表与执行模式。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>工作流执行结果,包含各步骤产物与最终状态。</returns>
    Task<WorkflowResult> ExecuteWorkflowAsync(WorkflowDefinition definition, CancellationToken ct = default);

    /// <summary>
    /// 异步查询指定工作流的当前状态。
    /// </summary>
    /// <param name="workflowId">工作流唯一标识。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>工作流状态快照,包含各步骤状态与完成进度。</returns>
    Task<WorkflowStatus> GetWorkflowStatusAsync(WorkflowId workflowId, CancellationToken ct = default);

    /// <summary>
    /// 异步取消指定工作流的执行。
    /// </summary>
    /// <param name="workflowId">工作流唯一标识。</param>
    /// <param name="ct">取消令牌。</param>
    Task CancelWorkflowAsync(WorkflowId workflowId, CancellationToken ct = default);
}
