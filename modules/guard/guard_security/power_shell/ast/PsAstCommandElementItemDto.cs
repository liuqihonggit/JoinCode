namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS commandElements 数组项 DTO — 命令名/参数的文本、类型与值
/// </summary>
public sealed class PsAstCommandElementItemDto {
    /// <summary>元素文本</summary>
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    /// <summary>元素 AST 类型</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    /// <summary>元素值（StringConstantExpressionAst 的 Value，可选）</summary>
    [JsonPropertyName("value")]
    public string? Value { get; set; }
}
