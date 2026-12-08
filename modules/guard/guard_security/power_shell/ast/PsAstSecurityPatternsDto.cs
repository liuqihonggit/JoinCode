namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 安全模式 DTO — 对应 securityPatterns 嵌套对象
/// </summary>
public sealed class PsAstSecurityPatternsDto {
    /// <summary>是否包含成员调用（.NET 方法调用）</summary>
    [JsonPropertyName("hasMemberInvocations")]
    public bool HasMemberInvocations { get; set; }

    /// <summary>是否包含子表达式 $(...) / @(...) / (...)</summary>
    [JsonPropertyName("hasSubExpressions")]
    public bool HasSubExpressions { get; set; }

    /// <summary>是否包含可展开字符串 "..."</summary>
    [JsonPropertyName("hasExpandableStrings")]
    public bool HasExpandableStrings { get; set; }

    /// <summary>是否包含脚本块 { ... }</summary>
    [JsonPropertyName("hasScriptBlocks")]
    public bool HasScriptBlocks { get; set; }
}
