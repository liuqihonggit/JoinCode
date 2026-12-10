namespace McpToolDispatch;

/// <summary>状态机状态</summary>
internal enum PollState {
    /// <summary>轮询中</summary>
    Polling,
    /// <summary>已完成(终态)</summary>
    Completed,
    /// <summary>等待超时(终态)</summary>
    Timeout,
    /// <summary>API 错误(终态)</summary>
    Error,
    /// <summary>fail-fast 终态:发现失败 job,立即返回</summary>
    FastFailed
}
