namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 补全项
/// </summary>
public sealed record LspCompletionItem {
    /// <summary>
    /// 标签
    /// </summary>
    [JsonPropertyName("label")]
    public string Label { get; init; } = string.Empty;

    /// <summary>
    /// 补全类型
    /// </summary>
    [JsonPropertyName("kind")]
    public int? Kind { get; init; }

    /// <summary>
    /// 详细信息
    /// </summary>
    [JsonPropertyName("detail")]
    public string? Detail { get; init; }

    /// <summary>
    /// 文档
    /// </summary>
    [JsonPropertyName("documentation")]
    public JsonElement? Documentation { get; init; }

    /// <summary>
    /// 插入文本
    /// </summary>
    [JsonPropertyName("insertText")]
    public string? InsertText { get; init; }
}
