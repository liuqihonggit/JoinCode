namespace Services.Lsp;

/// <summary>
/// LSP 调用层次项参数
/// </summary>
public sealed record LspCallHierarchyItemParam {
    /// <summary>调用层次项</summary>
    [JsonPropertyName("item")]
    public required LspCallHierarchyItem Item { get; init; }
}
