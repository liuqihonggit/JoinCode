namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 看门狗监控状态只读视图 — 把健康态、恢复建议与升级票据聚合成一份供工具面/诊断读取的快照（ADR 0227）。
/// </summary>
/// <param name="TaskId">任务句柄。</param>
/// <param name="Health">当前健康态。</param>
/// <param name="RecommendedAction">恢复建议动作（如 <c>Inspect</c> / <c>Cancel</c> / <c>Retry</c>）。</param>
/// <param name="Ticket">当前升级票据；未升级或已关单为 null。</param>
/// <param name="RecoveryNote">自动恢复结果说明；未触发为 null。</param>
public sealed record ToolTaskWatchdogStatus(
    TaskId TaskId,
    ToolTaskHealthState Health,
    string RecommendedAction,
    ToolTaskEscalationTicket? Ticket,
    string? RecoveryNote);

/// <summary>
/// 会话级常驻看门狗监控接口（ADR 0227）— 跨查询持有健康态与升级票据，并接受工具面查询/确认。
/// <para>实现位于 Brain.Query（<c>Core.Query.Perception.ToolTaskWatchdogMonitor</c>）；本接口放在 abstractions，
/// 让工具处理器只需依赖契约而不反向引用查询程序集。</para>
/// </summary>
public interface IToolTaskWatchdogMonitor {
    /// <summary>查询单个任务的看门狗状态；未命中返回 null。</summary>
    /// <param name="taskId">任务句柄。</param>
    ToolTaskWatchdogStatus? TryGetStatus(TaskId taskId);

    /// <summary>列出看门狗状态；<paramref name="sessionId"/> 非空时只保留该会话的任务。</summary>
    /// <param name="sessionId">会话 id（可选）。</param>
    IReadOnlyList<ToolTaskWatchdogStatus> ListStatuses(SessionId? sessionId = null);

    /// <summary>查询升级票据；未升级或已关单返回 null。</summary>
    /// <param name="taskId">任务句柄。</param>
    ToolTaskEscalationTicket? TryGetTicket(TaskId taskId);

    /// <summary>确认升级票据处置动作；票据不在等待确认态或已确认返回 false。</summary>
    /// <param name="taskId">任务句柄。</param>
    /// <param name="action">处置动作（<c>cancel</c> / <c>wait</c> 等）。</param>
    bool TryConfirmTicket(TaskId taskId, string action);

    /// <summary>清空指定会话的监控状态（会话翻页/结束清理时调用；不负责取消宿主任务）。</summary>
    /// <param name="sessionId">会话 id。</param>
    void ClearSession(SessionId sessionId);
}