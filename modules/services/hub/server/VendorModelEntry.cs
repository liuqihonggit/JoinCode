namespace Core.Hub.Server;

/// <summary>供应商模型条目 — /config/default 端点返回的模型信息。</summary>
public sealed class VendorModelEntry {
    /// <summary>模型 ID。</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>显示名称。</summary>
    [JsonPropertyName("displayName")]
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>上下文窗口大小。</summary>
    [JsonPropertyName("contextWindow")]
    public int ContextWindow { get; init; }
}
