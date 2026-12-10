namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 位置信息
/// </summary>
public sealed record LspLocation {
    /// <summary>
    /// 文档 URI
    /// </summary>
    [JsonPropertyName("uri")]
    public string Uri { get; init; } = string.Empty;

    /// <summary>
    /// 范围
    /// </summary>
    [JsonPropertyName("range")]
    public LspRange Range { get; init; } = new();
}
