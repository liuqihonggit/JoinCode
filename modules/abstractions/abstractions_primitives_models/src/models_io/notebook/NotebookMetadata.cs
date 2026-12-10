namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// Notebook元数据
/// </summary>
public sealed record NotebookMetadata {
    /// <summary>获取内核规范。</summary>
    [JsonPropertyName("kernelspec")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KernelSpec? KernelSpec { get; init; }

    /// <summary>获取语言信息。</summary>
    [JsonPropertyName("language_info")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LanguageInfo? LanguageInfo { get; init; }

    /// <summary>获取附加元数据。</summary>
    [JsonPropertyName("additional_data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, JsonElement>? AdditionalData { get; init; }
}
