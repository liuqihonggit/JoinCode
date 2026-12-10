namespace McpToolDispatch;

/// <summary>轮询结果类型(单次轮询 outcome)</summary>
internal enum PollOutcomeKind {
    /// <summary>已完成,触发返回</summary>
    Completed,
    /// <summary>未完成,继续轮询</summary>
    Continue,
    /// <summary>传输层瞬态错误,继续轮询</summary>
    TransientError,
    /// <summary>API 错误</summary>
    Error,
    /// <summary>fail-fast:发现失败,立即返回(不等 completed)</summary>
    FailFast
}
