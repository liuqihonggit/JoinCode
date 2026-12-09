namespace Services.Lsp;

/// <summary>
/// LSP LocationLink DTO — 用于从 LocationLink 响应提取 targetUri/targetRange，替代 TryGetPropertyValue 链式提取
/// </summary>
public sealed class LspLocationLinkDto {
    /// <summary>目标文档 URI</summary>
    [JsonPropertyName("targetUri")]
    public string? TargetUri { get; set; }

    /// <summary>目标范围</summary>
    [JsonPropertyName("targetRange")]
    public LspRange? TargetRange { get; set; }
}
