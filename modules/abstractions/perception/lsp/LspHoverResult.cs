namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 悬停结果
/// </summary>
public sealed record LspHoverResult {
    /// <summary>
    /// 内容
    /// </summary>
    [JsonPropertyName("contents")]
    public JsonElement? Contents { get; init; }

    /// <summary>
    /// 范围
    /// </summary>
    [JsonPropertyName("range")]
    public LspRange? Range { get; init; }
}
