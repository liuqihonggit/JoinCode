namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 调用层次项
/// </summary>
public sealed record LspCallHierarchyItem {
    /// <summary>
    /// 符号名称
    /// </summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// 符号类型
    /// </summary>
    [JsonPropertyName("kind")]
    public int Kind { get; init; }

    /// <summary>
    /// 文档 URI
    /// </summary>
    [JsonPropertyName("uri")]
    public string Uri { get; init; } = string.Empty;

    /// <summary>
    /// 符号范围
    /// </summary>
    [JsonPropertyName("range")]
    public LspRange Range { get; init; } = new();

    /// <summary>
    /// 选中范围
    /// </summary>
    [JsonPropertyName("selectionRange")]
    public LspRange SelectionRange { get; init; } = new();

    /// <summary>
    /// 详细信息
    /// </summary>
    [JsonPropertyName("detail")]
    public string? Detail { get; init; }
}
