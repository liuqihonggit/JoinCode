namespace McpToolDispatch;

/// <summary>
/// PR checks 等待结果
/// </summary>
internal sealed record PrWaitResult {
    /// <summary>结果类型(Completed/Timeout/Error)</summary>
    public required RunWaitOutcome Outcome { get; init; }
    /// <summary>checks 汇总文本(N 通过, M 失败, ...)</summary>
    public string? Summary { get; init; }
    /// <summary>失败的 check 数量(Completed 时填充)</summary>
    public int FailCount { get; init; }
    /// <summary>check-runs JSON 原文</summary>
    public string? Body { get; init; }
    /// <summary>错误信息(Error 时填充)</summary>
    public string? Error { get; init; }
    /// <summary>轮询次数</summary>
    public int PollCount { get; init; }
    /// <summary>已耗时(毫秒)</summary>
    public long ElapsedMs { get; init; }

    internal static PrWaitResult Completed(string summary, int failCount, string body, int pollCount, long elapsedMs)
        => new() { Outcome = RunWaitOutcome.Completed, Summary = summary, FailCount = failCount, Body = body, PollCount = pollCount, ElapsedMs = elapsedMs };

    internal static PrWaitResult FromTimeout(string summary, string body, int pollCount, long elapsedMs)
        => new() { Outcome = RunWaitOutcome.Timeout, Summary = summary, Body = body, PollCount = pollCount, ElapsedMs = elapsedMs };

    internal static PrWaitResult FromError(string error, int pollCount)
        => new() { Outcome = RunWaitOutcome.Error, Error = error, PollCount = pollCount };
}
