namespace McpToolDispatch;

/// <summary>
/// Run jobs fail-fast 监控结果
/// </summary>
internal sealed record JobWatchResult {
    /// <summary>结果类型(Completed/FailFast/Timeout/Error)</summary>
    public required RunWaitOutcome Outcome { get; init; }
    /// <summary>Run conclusion(Completed 时填充)</summary>
    public string? RunConclusion { get; init; }
    /// <summary>失败 job ID 列表(FailFast/Completed 时填充)</summary>
    public List<long> FailedJobIds { get; init; } = [];
    /// <summary>进度汇总文本</summary>
    public string? Summary { get; init; }
    /// <summary>错误信息(Error 时填充)</summary>
    public string? Error { get; init; }
    /// <summary>轮询次数</summary>
    public int PollCount { get; init; }
    /// <summary>已耗时(毫秒)</summary>
    public long ElapsedMs { get; init; }

    internal static JobWatchResult Completed(string? conclusion, List<long> failedJobIds, string summary, int pollCount, long elapsedMs)
        => new() { Outcome = RunWaitOutcome.Completed, RunConclusion = conclusion, FailedJobIds = failedJobIds, Summary = summary, PollCount = pollCount, ElapsedMs = elapsedMs };

    internal static JobWatchResult FailFast(string? conclusion, List<long> failedJobIds, string summary, int pollCount, long elapsedMs)
        => new() { Outcome = RunWaitOutcome.FailFast, RunConclusion = conclusion, FailedJobIds = failedJobIds, Summary = summary, PollCount = pollCount, ElapsedMs = elapsedMs };

    internal static JobWatchResult FromTimeout(string summary, int pollCount, long elapsedMs)
        => new() { Outcome = RunWaitOutcome.Timeout, Summary = summary, PollCount = pollCount, ElapsedMs = elapsedMs };

    internal static JobWatchResult FromError(string error, int pollCount)
        => new() { Outcome = RunWaitOutcome.Error, Error = error, PollCount = pollCount };
}
