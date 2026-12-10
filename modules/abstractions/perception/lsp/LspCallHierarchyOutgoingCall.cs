namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 传出调用
/// </summary>
public sealed record LspCallHierarchyOutgoingCall {
    /// <summary>
    /// 被调用方
    /// </summary>
    [JsonPropertyName("to")]
    public LspCallHierarchyItem To { get; init; } = new();

    /// <summary>
    /// 调用范围列表
    /// </summary>
    [JsonPropertyName("fromRanges")]
    public List<LspRange> FromRanges { get; init; } = new();
}
