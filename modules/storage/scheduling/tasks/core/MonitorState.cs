namespace Core.Scheduling.Tasks;

/// <summary>
/// MCP 监控会话状态枚举。
/// </summary>
public enum MonitorState {
    /// <summary>启动中 — 尚未完成首次连接。</summary>
    [EnumValue("starting")] Starting = 0,
    /// <summary>运行中 — 正常轮询中。</summary>
    [EnumValue("running")] Running = 1,
    /// <summary>已停止 — 主动停止或异常退出。</summary>
    [EnumValue("stopped")] Stopped = 3,
    /// <summary>错误 — 连接失败或运行异常。</summary>
    [EnumValue("error")] Error = 4
}
