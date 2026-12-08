namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 语句 DTO — discriminated union，Type 字段区分不同语句类型（PipelineAst/IfStatementAst 等）
/// <para>公共字段统一 DTO 化，不同 type 的特有字段未出现（脚本仅输出公共字段）</para>
/// </summary>
public sealed class PsAstStatementDto {
    /// <summary>语句类型（PipelineAst, IfStatementAst, AssignmentStatementAst 等）</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    /// <summary>完整文本</summary>
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    /// <summary>主命令元素列表（管道段）</summary>
    [JsonPropertyName("elements")]
    public List<PsAstElementDto> Elements { get; set; } = [];

    /// <summary>嵌套命令列表</summary>
    [JsonPropertyName("nestedCommands")]
    public List<PsAstElementDto> NestedCommands { get; set; } = [];

    /// <summary>语句级重定向</summary>
    [JsonPropertyName("redirections")]
    public List<PsAstRedirectionDto> Redirections { get; set; } = [];

    /// <summary>安全模式（可选，存在时非 null）</summary>
    [JsonPropertyName("securityPatterns")]
    public PsAstSecurityPatternsDto? SecurityPatterns { get; set; }
}
