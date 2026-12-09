namespace Services.Lsp;

/// <summary>
/// LSP references 请求参数
/// </summary>
public sealed partial class LspReferenceParams {
    /// <summary>文本文档标识符</summary>
    [JsonPropertyName("textDocument")]
    public required LspTextDocumentIdentifier TextDocument { get; init; }

    /// <summary>光标位置</summary>
    [JsonPropertyName("position")]
    public required LspPosition Position { get; init; }

    /// <summary>引用查询上下文</summary>
    [JsonPropertyName("context")]
    public required LspReferenceContext Context { get; init; }
}
