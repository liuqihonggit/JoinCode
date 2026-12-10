namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 文档符号
/// </summary>
public sealed record LspDocumentSymbol {
    /// <summary>
    /// 符号名称
    /// </summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// 详细信息
    /// </summary>
    [JsonPropertyName("detail")]
    public string? Detail { get; init; }

    /// <summary>
    /// 符号类型
    /// </summary>
    [JsonPropertyName("kind")]
    public int Kind { get; init; }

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
    /// 子符号
    /// </summary>
    [JsonPropertyName("children")]
    public List<LspDocumentSymbol>? Children { get; init; }
}
