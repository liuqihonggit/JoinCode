namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// 语言信息
/// </summary>
public sealed record LanguageInfo {
    /// <summary>获取语言名称。</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    /// <summary>获取语言版本。</summary>
    [JsonPropertyName("version")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Version { get; init; }

    /// <summary>获取 MIME 类型。</summary>
    [JsonPropertyName("mimetype")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MimeType { get; init; }

    /// <summary>获取文件扩展名。</summary>
    [JsonPropertyName("file_extension")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FileExtension { get; init; }
}
