namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 重定向 DTO — discriminated union，Type 区分 MergingRedirectionAst/FileRedirectionAst
/// <para>Merging 类型仅用 Type 字段；File 类型额外使用 Append/FromStream/LocationText</para>
/// </summary>
public sealed class PsAstRedirectionDto {
    /// <summary>重定向类型（MergingRedirectionAst/FileRedirectionAst）</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    /// <summary>是否追加模式（仅 FileRedirectionAst）</summary>
    [JsonPropertyName("append")]
    public bool Append { get; set; }

    /// <summary>来源流（仅 FileRedirectionAst：Error/All/Output）</summary>
    [JsonPropertyName("fromStream")]
    public string FromStream { get; set; } = string.Empty;

    /// <summary>目标位置文本（仅 FileRedirectionAst）</summary>
    [JsonPropertyName("locationText")]
    public string LocationText { get; set; } = string.Empty;
}
