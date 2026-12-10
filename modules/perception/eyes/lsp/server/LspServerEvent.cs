namespace Services.Lsp.Internal;

/// <summary>
/// LSP 服务器事件 — 触发状态转换的事件（ADR 0040 事件枚举）
/// </summary>
internal enum LspServerEvent {
    /// <summary>启动请求 — Stopped/Error → Starting</summary>
    Start,
    /// <summary>连接成功 — Starting → Running</summary>
    ConnectSucceeded,
    /// <summary>连接失败 — Starting → Error</summary>
    ConnectFailed,
    /// <summary>开始停止 — Running/Starting/Error → Stopping</summary>
    BeginStop,
    /// <summary>停止成功 — Stopping → Stopped</summary>
    StopSucceeded,
    /// <summary>停止失败 — Stopping → Error</summary>
    StopFailed,
}
