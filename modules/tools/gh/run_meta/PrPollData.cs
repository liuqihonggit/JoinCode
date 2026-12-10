namespace McpToolDispatch;

/// <summary>PR checks 单次轮询值</summary>
internal sealed record PrPollData {
    /// <summary>checks 汇总文本(N 通过, M 失败, ...)</summary>
    public required string Summary { get; init; }
    /// <summary>失败的 check 数量</summary>
    public int FailCount { get; init; }
    /// <summary>check-runs JSON 原文</summary>
    public required string Body { get; init; }
}
