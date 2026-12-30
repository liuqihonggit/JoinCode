namespace Core.Scheduling.Tasks;

/// <summary>
/// MCP 监控事件参数 — 当监控检测到 tools_update/resources_update 等事件时触发。
/// </summary>
public sealed partial class McpMonitorEventArgs : EventArgs {
    /// <summary>监控会话唯一标识。</summary>
    public required MonitorId MonitorId { get; init; }
    /// <summary>监控的 MCP 服务器名称。</summary>
    public required string ServerName { get; init; }
    /// <summary>事件类型,如 tools_update、resources_update。</summary>
    public required string EventType { get; init; }
    /// <summary>事件数据字典,键为数据名,值为 JSON 元素。</summary>
    public required Dictionary<string, JsonElement> Data { get; init; }
    /// <summary>事件时间戳,默认 UTC 当前时间。</summary>
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}
