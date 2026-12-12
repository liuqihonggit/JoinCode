namespace Core.Hub.Server;

/// <summary>模型信息 DTO。</summary>
public sealed class HubModelInfo {
    /// <summary>模型名称。</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>所属 Provider。</summary>
    [JsonPropertyName("provider")]
    public string Provider { get; init; } = string.Empty;

    /// <summary>拥有者。</summary>
    [JsonPropertyName("owned_by")]
    public string OwnedBy { get; init; } = string.Empty;

    /// <summary>上下文窗口大小。</summary>
    [JsonPropertyName("context_window")]
    public int ContextWindow { get; init; }

    /// <summary>该模型所属供应商当前是否有可用凭据（旧版 Hub 不返回时默认 true，客户端保持原行为）。</summary>
    [JsonPropertyName("available")]
    public bool Available { get; init; } = true;
}
