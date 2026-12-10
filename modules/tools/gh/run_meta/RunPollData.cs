namespace McpToolDispatch;

/// <summary>Run 单次轮询值</summary>
internal sealed record RunPollData {
    /// <summary>Run status(queued/in_progress/completed)</summary>
    public required string Status { get; init; }
    /// <summary>Run conclusion(success/failure 等,completed 时有值)</summary>
    public string? Conclusion { get; init; }
    /// <summary>Run 详情 JSON 原文</summary>
    public required string Body { get; init; }
}
