namespace Core.Scheduling.Tasks;

/// <summary>
/// MCP 监控状态 — 描述单个监控会话的当前状态与统计信息。
/// </summary>
public sealed partial class McpMonitorStatus {
    /// <summary>监控会话唯一标识。</summary>
    public required MonitorId MonitorId { get; init; }
    /// <summary>监控的 MCP 服务器名称。</summary>
    public required string ServerName { get; init; }
    /// <summary>监控会话当前状态。</summary>
    public required MonitorState State { get; init; }
    /// <summary>监控启动时间。</summary>
    public DateTime StartedAt { get; init; }
    /// <summary>已接收事件数。</summary>
    public int EventsReceived { get; init; }
    /// <summary>最近一次事件时间,可选。</summary>
    public DateTime? LastEventAt { get; init; }
}
