namespace Core.Scheduling.Tasks;

/// <summary>
/// MCP 监控任务执行器接口 — 提供 MCP 服务器监控的启动、停止、查询与事件订阅能力。
/// </summary>
public interface IMonitorMcpTaskExecutor {
    /// <summary>
    /// 异步启动对指定 MCP 服务器的监控。
    /// </summary>
    /// <param name="config">监控配置,包含服务器名、轮询间隔、事件过滤等。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>监控会话唯一标识。</returns>
    Task<MonitorId> StartMonitoringAsync(McpMonitorConfig config, CancellationToken ct = default);

    /// <summary>
    /// 异步停止指定监控会话。
    /// </summary>
    /// <param name="monitorId">监控会话唯一标识。</param>
    /// <param name="ct">取消令牌。</param>
    Task StopMonitoringAsync(MonitorId monitorId, CancellationToken ct = default);

    /// <summary>
    /// 异步获取所有活跃监控会话的状态列表。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    /// <returns>活跃监控状态只读列表。</returns>
    Task<IReadOnlyList<McpMonitorStatus>> GetActiveMonitorsAsync(CancellationToken ct = default);

    /// <summary>
    /// 监控事件 — 当 MCP 服务器发生 tools_update/resources_update 等事件时触发。
    /// </summary>
    event EventHandler<McpMonitorEventArgs>? MonitorEvent;
}
