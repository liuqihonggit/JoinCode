namespace JoinCode.Abstractions.Models.Skill;

public sealed class ParameterValidation {
    /// <summary>获取最小值。</summary>
    [JsonPropertyName("min")]
    public double? Min { get; init; }

    /// <summary>获取最大值。</summary>
    [JsonPropertyName("max")]
    public double? Max { get; init; }

    /// <summary>获取最小长度。</summary>
    [JsonPropertyName("min_length")]
    public int? MinLength { get; init; }

    /// <summary>获取最大长度。</summary>
    [JsonPropertyName("max_length")]
    public int? MaxLength { get; init; }

    /// <summary>获取正则模式。</summary>
    [JsonPropertyName("pattern")]
    public string? Pattern { get; init; }

    /// <summary>获取枚举值列表。</summary>
    [JsonPropertyName("enum")]
    public IReadOnlyList<string> EnumValues { get; init; } = [];
}
