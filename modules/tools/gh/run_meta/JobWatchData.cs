namespace McpToolDispatch;

/// <summary>Run jobs fail-fast 监控单次轮询值</summary>
internal sealed record JobWatchData {
    /// <summary>Run status(queued/in_progress/completed)</summary>
    public required string RunStatus { get; init; }
    /// <summary>Run conclusion(completed 时有值)</summary>
    public string? RunConclusion { get; init; }
    /// <summary>已失败的 job ID 列表(fail-fast 触发依据)</summary>
    public List<long> FailedJobIds { get; init; } = [];
    /// <summary>进度汇总文本(N 完成, M 失败, ...)</summary>
    public required string Summary { get; init; }
}
