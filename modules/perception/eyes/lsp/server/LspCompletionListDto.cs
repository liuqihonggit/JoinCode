namespace Services.Lsp;

/// <summary>
/// LSP CompletionList DTO — 用于从 CompletionList 响应提取 items，替代 TryGetPropertyValue 链式提取
/// </summary>
public sealed class LspCompletionListDto {
    /// <summary>补全项列表</summary>
    [JsonPropertyName("items")]
    public List<LspCompletionItem> Items { get; set; } = [];
}
