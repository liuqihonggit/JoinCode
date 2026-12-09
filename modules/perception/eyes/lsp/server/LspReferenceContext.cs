namespace Services.Lsp;

/// <summary>
/// LSP references 上下文 — 控制是否包含声明
/// </summary>
public sealed partial class LspReferenceContext {
    /// <summary>是否在结果中包含声明位置</summary>
    [JsonPropertyName("includeDeclaration")]
    public required bool IncludeDeclaration { get; init; }
}
