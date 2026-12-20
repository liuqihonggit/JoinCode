namespace Core.Agents.Coordinator;

/// <summary>
/// 后台任务释放中间件 — 在 Agent 释放管道中取消该 Agent 启动的所有后台 Shell 任务，
/// 以及它派发的托管工具任务（DSG069，按 OwnerAgentId 归属取消）。
/// </summary>
public sealed partial class DisposeShellTasksMiddleware : ServiceEntity, IAgentDisposeMiddleware {

    /// <summary>
    /// 构造后台任务释放中间件实例
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="actuatorRegistry">可选系统执行器注册表，缺省时跳过 Shell 任务取消</param>
    /// <param name="toolTaskHost">可选托管工具任务宿主，缺省时跳过工具任务取消</param>
    public DisposeShellTasksMiddleware(
        ILogger<DisposeShellTasksMiddleware> logger,
        ISystemActuatorRegistry? actuatorRegistry = null,
        IToolTaskHost? toolTaskHost = null) {
        _logger = logger;
        _actuatorRegistry = actuatorRegistry;
        _toolTaskHost = toolTaskHost;
    }
    private readonly ISystemActuatorRegistry? _actuatorRegistry;
    private readonly IToolTaskHost? _toolTaskHost;
    private readonly ILogger<DisposeShellTasksMiddleware> _logger;

    /// <summary>
    /// 执行中间件逻辑：先取消后台 Shell 任务，再取消该 Agent 派发的托管工具任务，然后继续管道
    /// </summary>
    /// <param name="ctx">Agent 释放上下文</param>
    /// <param name="next">管道下一步委托</param>
    /// <param name="ct">取消令牌</param>
    public async Task InvokeAsync(AgentDisposeContext ctx, MiddlewareDelegate<AgentDisposeContext> next, CancellationToken ct) {
        if (_actuatorRegistry is not null) {
            try {
                var cancelledCount = await _actuatorRegistry.CancelTasksForAgentAsync(ctx.AgentId, ctx.CancellationToken).ConfigureAwait(false);
                ctx.CancelledShellTaskCount = cancelledCount;
                if (cancelledCount > 0) {
                    _logger.LogInformation("[AgentCoordinator] 已取消Agent {AgentId} 的 {Count} 个后台Shell任务", ctx.AgentId, cancelledCount);
                }
            } catch (Exception ex) {
                _logger.LogWarning(ex, "[AgentCoordinator] 清理Agent {AgentId} 后台Shell任务时发生异常", ctx.AgentId);
            }
        }

        if (_toolTaskHost is not null) {
            try {
                var cancelledToolTasks = _toolTaskHost.CancelByAgent(ctx.AgentId);
                ctx.CancelledToolTaskCount = cancelledToolTasks;
                if (cancelledToolTasks > 0) {
                    _logger.LogInformation("[AgentCoordinator] 已取消Agent {AgentId} 的 {Count} 个托管工具任务", ctx.AgentId, cancelledToolTasks);
                }
            } catch (Exception ex) {
                _logger.LogWarning(ex, "[AgentCoordinator] 清理Agent {AgentId} 托管工具任务时发生异常", ctx.AgentId);
            }
        }

        await next(ctx, ct).ConfigureAwait(false);
    }
}