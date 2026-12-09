namespace Services.Lsp;

/// <summary>
/// LSP 文本文档位置参数（文档 + 光标位置）
/// </summary>
public sealed partial class LspTextDocumentPositionParams {
    /// <summary>文本文档标识符</summary>
    [JsonPropertyName("textDocument")]
    public required LspTextDocumentIdentifier TextDocument { get; init; }

    /// <summary>光标位置</summary>
    [JsonPropertyName("position")]
    public required LspPosition Position { get; init; }
}
