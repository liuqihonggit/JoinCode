namespace Services.Lsp;

/// <summary>
/// LSP 文本文档标识符（仅含 uri）
/// </summary>
public sealed partial class LspTextDocumentIdentifier {
    /// <summary>文档 URI</summary>
    [JsonPropertyName("uri")]
    public required string Uri { get; init; }
}
