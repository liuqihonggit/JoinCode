namespace Services.Lsp;

/// <summary>
/// LSP textDocument/didOpen 通知参数
/// </summary>
public sealed partial class LspDidOpenTextDocumentParams {
    /// <summary>已打开的文本文档项</summary>
    [JsonPropertyName("textDocument")]
    public required LspTextDocumentItem TextDocument { get; init; }
}
