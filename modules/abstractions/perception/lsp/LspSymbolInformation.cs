namespace JoinCode.Abstractions.Interfaces.Lsp;

/// <summary>
/// LSP 符号信息
/// </summary>
public sealed record LspSymbolInformation {
    /// <summary>
    /// 符号名称
    /// </summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// 符号类型
    /// </summary>
    [JsonPropertyName("kind")]
    public int Kind { get; init; }

    /// <summary>
    /// 位置
    /// </summary>
    [JsonPropertyName("location")]
    public LspLocation Location { get; init; } = new();

    /// <summary>
    /// 容器名称
    /// </summary>
    [JsonPropertyName("containerName")]
    public string? ContainerName { get; init; }
}
