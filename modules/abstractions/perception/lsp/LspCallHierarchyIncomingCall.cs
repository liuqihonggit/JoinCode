namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 传入调用
/// </summary>
public sealed record LspCallHierarchyIncomingCall {
    /// <summary>
    /// 调用方
    /// </summary>
    [JsonPropertyName("from")]
    public LspCallHierarchyItem From { get; init; } = new();

    /// <summary>
    /// 调用范围列表
    /// </summary>
    [JsonPropertyName("fromRanges")]
    public List<LspRange> FromRanges { get; init; } = new();
}
