namespace Core.Query.DToT;

/// <summary>图运行终态。</summary>
internal enum DToTTerminal {
    /// <summary>放行旧链路（正常执行）。</summary>
    Pass,
    /// <summary>确定性短路回显，不调用模型。</summary>
    ShortCircuitEcho,
    /// <summary>异常/超时统一放行。</summary>
    FailOpen,
    /// <summary>停在 S3，等待下一轮用户回答。</summary>
    Suspended,
}
