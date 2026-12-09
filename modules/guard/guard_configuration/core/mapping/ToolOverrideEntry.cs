namespace Core.Configuration;

/// <summary>
/// 单个模式的工具覆盖 — 增量合并到硬编码默认值
/// </summary>
public sealed class ToolOverrideEntry {
    /// <summary>该模式下额外允许的工具列表</summary>
    [JsonPropertyName("allow")]
    public List<string> Allow { get; init; } = [];

    /// <summary>该模式下额外拒绝的工具列表</summary>
    [JsonPropertyName("deny")]
    public List<string> Deny { get; init; } = [];
}
