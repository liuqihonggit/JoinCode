namespace McpToolDispatch;

/// <summary>
/// Run 等待结果
/// </summary>
internal sealed record RunWaitResult {
    /// <summary>结果类型(Completed/Timeout/Error)</summary>
    public required RunWaitOutcome Outcome { get; init; }
    /// <summary>Run conclusion(success/failure/cancelled 等),Timeout 时为当前 status</summary>
    public string? Conclusion { get; init; }
    /// <summary>Run 详情 JSON 原文</summary>
    public string? Body { get; init; }
    /// <summary>错误信息(Error 时填充)</summary>
    public string? Error { get; init; }
    /// <summary>轮询次数</summary>
    public int PollCount { get; init; }
    /// <summary>已耗时(毫秒)</summary>
    public long ElapsedMs { get; init; }

    internal static RunWaitResult Completed(string conclusion, string body, int pollCount, long elapsedMs)
        => new() { Outcome = RunWaitOutcome.Completed, Conclusion = conclusion, Body = body, PollCount = pollCount, ElapsedMs = elapsedMs };

    internal static RunWaitResult FromTimeout(string status, string body, string? failure, int pollCount, long elapsedMs)
        => new() { Outcome = RunWaitOutcome.Timeout, Conclusion = status, Body = body, Error = failure, PollCount = pollCount, ElapsedMs = elapsedMs };

    internal static RunWaitResult FromError(string error, int pollCount)
        => new() { Outcome = RunWaitOutcome.Error, Error = error, PollCount = pollCount };
}
