namespace Services.Lsp;

/// <summary>
/// LSP 文本文档项（含 uri、languageId、version、text）
/// </summary>
public sealed partial class LspTextDocumentItem {
    /// <summary>文档 URI</summary>
    [JsonPropertyName("uri")]
    public required string Uri { get; init; }

    /// <summary>语言标识符</summary>
    [JsonPropertyName("languageId")]
    public required string LanguageId { get; init; }

    /// <summary>文档版本号</summary>
    [JsonPropertyName("version")]
    public required int Version { get; init; }

    /// <summary>文档全文内容</summary>
    [JsonPropertyName("text")]
    public required string Text { get; init; }
}
