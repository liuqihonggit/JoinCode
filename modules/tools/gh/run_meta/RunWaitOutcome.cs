namespace McpToolDispatch;

/// <summary>
/// 等待结果类型
/// </summary>
internal enum RunWaitOutcome {
    /// <summary>已完成(status==completed)</summary>
    Completed,
    /// <summary>等待超时</summary>
    Timeout,
    /// <summary>API 调用错误</summary>
    Error,
    /// <summary>fail-fast:运行中发现失败 job,立即返回(不等 run completed)</summary>
    FailFast
}
