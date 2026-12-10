namespace JoinCode.Abstractions.Models.Skill;

public sealed class LoopConfig {
    /// <summary>获取循环次数。</summary>
    [JsonPropertyName("count")]
    public int? Count { get; init; }

    /// <summary>获取循环条件表达式。</summary>
    [JsonPropertyName("condition")]
    public string? Condition { get; init; }

    /// <summary>获取循环变量名。</summary>
    [JsonPropertyName("variable")]
    public string? Variable { get; init; }

    /// <summary>获取循环体步骤列表。</summary>
    [JsonPropertyName("body")]
    public List<SkillStep> Body { get; init; } = [];

    /// <summary>获取最大迭代次数。</summary>
    [JsonPropertyName("max_iterations")]
    public int MaxIterations { get; init; } = 100;
}
