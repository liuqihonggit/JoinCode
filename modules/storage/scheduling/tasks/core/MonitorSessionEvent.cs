namespace Core.Scheduling.Tasks;

/// <summary>
/// 监控会话事件 — 触发状态转换的事件（ADR 0040 事件枚举）
/// </summary>
internal enum MonitorSessionEvent {
    /// <summary>启动成功 — Starting → Running</summary>
    Started,
    /// <summary>出错 — Starting/Running → Error</summary>
    Fail,
    /// <summary>重连恢复 — Error → Running</summary>
    Recover,
    /// <summary>停止 — Running/Starting/Error → Stopped</summary>
    Stop,
}
