namespace Services.Lsp.Internal;

/// <summary>
/// LSP 服务器状态 — 与 Clock 组件的 ServiceStatus 结构相似，
/// 唯一差异：Error（可恢复错误）vs Failed（彻底失败）
/// </summary>
public enum LspServerState {
    /// <summary>已停止 — 初始状态</summary>
    [EnumValue("stopped")] Stopped,
    /// <summary>启动中 — 正在连接 LSP 进程</summary>
    [EnumValue("starting")] Starting,
    /// <summary>运行中 — 已连接且可收发请求</summary>
    [EnumValue("running")] Running,
    /// <summary>停止中 — 正在断开连接</summary>
    [EnumValue("stopping")] Stopping,
    /// <summary>可恢复错误 — 非彻底失败，可重试启动</summary>
    [EnumValue("error")] Error
}
