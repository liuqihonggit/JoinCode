namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS AST 解析顶层结果 DTO — 对应 pwsh 脚本输出的 JSON 根对象
/// </summary>
public sealed class PsAstResultDto {
    /// <summary>是否解析成功（无语法错误）</summary>
    [JsonPropertyName("valid")]
    public bool Valid { get; set; }

    /// <summary>解析错误列表</summary>
    [JsonPropertyName("errors")]
    public List<PsAstErrorDto> Errors { get; set; } = [];

    /// <summary>语句列表</summary>
    [JsonPropertyName("statements")]
    public List<PsAstStatementDto> Statements { get; set; } = [];

    /// <summary>变量引用列表</summary>
    [JsonPropertyName("variables")]
    public List<PsAstVariableDto> Variables { get; set; } = [];

    /// <summary>是否包含 stop-parsing token (--%)</summary>
    [JsonPropertyName("hasStopParsing")]
    public bool HasStopParsing { get; set; }

    /// <summary>原始命令文本</summary>
    [JsonPropertyName("originalCommand")]
    public string OriginalCommand { get; set; } = string.Empty;

    /// <summary>.NET 类型字面量列表</summary>
    [JsonPropertyName("typeLiterals")]
    public List<string> TypeLiterals { get; set; } = [];

    /// <summary>是否包含 using 语句</summary>
    [JsonPropertyName("hasUsingStatements")]
    public bool HasUsingStatements { get; set; }

    /// <summary>是否包含 #Requires 指令</summary>
    [JsonPropertyName("hasScriptRequirements")]
    public bool HasScriptRequirements { get; set; }
}
