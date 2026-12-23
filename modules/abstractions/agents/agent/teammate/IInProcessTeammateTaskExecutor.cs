namespace Core.Scheduling.Tasks;

/// <summary>
/// 进程内 Teammate 任务执行器接口 — 提供 teammate 的执行、消息通信、状态查询、停止/终止/中断能力。
/// </summary>
public interface IInProcessTeammateTaskExecutor {
    /// <summary>
    /// 异步执行一个 teammate 任务。
    /// </summary>
    /// <param name="definition">teammate 定义,包含任务描述、Agent 配置与执行选项。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>teammate 任务执行结果。</returns>
    Task<AgentTaskResult> ExecuteTeammateAsync(InProcessTeammateDefinition definition, CancellationToken ct = default);

    /// <summary>
    /// 异步向指定 teammate 发送协调消息。
    /// </summary>
    /// <param name="teammateId">teammate 唯一标识。</param>
    /// <param name="message">协调消息。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>是否成功投递到消息总线。</returns>
    Task<bool> SendMessageToTeammateAsync(TeammateId teammateId, CoordinatorMessage message, CancellationToken ct = default);

    /// <summary>
    /// 异步获取所有活跃 teammate 的标识列表。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    /// <returns>活跃 teammate 标识集合。</returns>
    Task<IEnumerable<TeammateId>> GetActiveTeammatesAsync(CancellationToken ct = default);

    /// <summary>
    /// 异步获取所有活跃 teammate 的状态快照,供 GUI 渲染子会话树。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    /// <returns>活跃 teammate 状态快照集合。</returns>
    Task<IEnumerable<TeammateStateSnapshot>> GetActiveTeammateSnapshotsAsync(CancellationToken ct = default);

    /// <summary>
    /// 异步停止指定 teammate — 取消生命周期并清理资源。
    /// </summary>
    /// <param name="teammateId">teammate 唯一标识。</param>
    /// <param name="ct">取消令牌。</param>
    Task StopTeammateAsync(TeammateId teammateId, CancellationToken ct = default);

    /// <summary>
    /// 异步终止指定 teammate — 发送 ShutdownRequest 消息,teammate 自行退出。
    /// </summary>
    /// <param name="teammateId">teammate 唯一标识。</param>
    /// <param name="reason">终止原因,可选。</param>
    /// <param name="ct">取消令牌。</param>
    Task TerminateTeammateAsync(TeammateId teammateId, string? reason = null, CancellationToken ct = default);

    /// <summary>
    /// 异步查询指定 teammate 是否处于空闲状态。
    /// </summary>
    /// <param name="teammateId">teammate 唯一标识。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>是否空闲。</returns>
    Task<bool> IsTeammateIdleAsync(TeammateId teammateId, CancellationToken ct = default);

    /// <summary>
    /// 异步中断指定 teammate 的当前 per-turn work — 不杀生命周期,teammate 进入 idle 等待下一轮。
    /// </summary>
    /// <param name="teammateId">teammate 唯一标识。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>是否成功中断(不存在或无活跃 work 时返回 false)。</returns>
    Task<bool> InterruptTeammateAsync(TeammateId teammateId, CancellationToken ct = default);

    /// <summary>
    /// teammate 完成事件 — teammate 正常完成或被终止时触发。
    /// </summary>
    event EventHandler<TeammateCompletedEventArgs>? TeammateCompleted;
}
