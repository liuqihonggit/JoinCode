namespace Services.Lsp;

/// <summary>
/// LSP workspace/symbol 请求参数
/// </summary>
public sealed partial class LspWorkspaceSymbolParams {
    /// <summary>符号查询字符串</summary>
    [JsonPropertyName("query")]
    public required string Query { get; init; }
}
