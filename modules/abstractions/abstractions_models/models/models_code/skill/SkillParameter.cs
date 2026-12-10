namespace JoinCode.Abstractions.Models.Skill;

public sealed class SkillParameter {
    /// <summary>获取参数类型。</summary>
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    /// <summary>获取参数描述。</summary>
    [JsonPropertyName("description")]
    public required string Description { get; init; }

    /// <summary>获取是否必填。</summary>
    [JsonPropertyName("required")]
    public bool Required { get; init; } = true;

    /// <summary>获取参数默认值。</summary>
    [JsonPropertyName("default")]
    public object? DefaultValue { get; init; }

    /// <summary>获取参数验证规则。</summary>
    [JsonPropertyName("validation")]
    public ParameterValidation? Validation { get; init; }
}
