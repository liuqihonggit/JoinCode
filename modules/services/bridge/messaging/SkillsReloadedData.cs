namespace Core.Bridge;

/// <summary>技能重新加载结果数据</summary>
public sealed record SkillsReloadedData {
    /// <summary>是否已重新加载</summary>
    [JsonPropertyName("reloaded")]
    public required bool Reloaded { get; init; }
}
