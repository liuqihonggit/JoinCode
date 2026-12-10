namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// 内核规范
/// </summary>
public sealed record KernelSpec {
    /// <summary>获取内核显示名称。</summary>
    [JsonPropertyName("display_name")]
    public string DisplayName { get; init; } = "";

    /// <summary>获取内核语言。</summary>
    [JsonPropertyName("language")]
    public string Language { get; init; } = "";

    /// <summary>获取内核名称。</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";
}
