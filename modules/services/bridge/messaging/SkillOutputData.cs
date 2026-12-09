namespace Core.Bridge;

/// <summary>技能输出数据</summary>
public sealed record SkillOutputData {
    /// <summary>技能执行输出文本</summary>
    [JsonPropertyName("output")]
    public required string Output { get; init; }
}
