namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 命令元素 DTO — 对应 elements/nestedCommands 数组项
/// <para>discriminated union：Type="CommandAst" 才是命令，其他类型（CommandExpressionAst 等）跳过</para>
/// </summary>
public sealed class PsAstElementDto {
    /// <summary>元素类型（CommandAst/CommandExpressionAst 等）</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    /// <summary>完整文本</summary>
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    /// <summary>命令元素列表（命令名 + 参数）</summary>
    [JsonPropertyName("commandElements")]
    public List<PsAstCommandElementItemDto> CommandElements { get; set; } = [];

    /// <summary>重定向列表</summary>
    [JsonPropertyName("redirections")]
    public List<PsAstRedirectionDto> Redirections { get; set; } = [];
}
