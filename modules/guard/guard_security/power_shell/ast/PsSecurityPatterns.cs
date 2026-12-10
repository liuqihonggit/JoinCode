namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// 安全模式 — 对齐 TS securityPatterns
/// </summary>
public sealed class PsSecurityPatterns {
    /// <summary>是否包含成员调用（.NET 方法调用）</summary>
    public bool HasMemberInvocations { get; init; }

    /// <summary>是否包含子表达式 $(...) / @(...) / (...)</summary>
    public bool HasSubExpressions { get; init; }

    /// <summary>是否包含可展开字符串 "..."</summary>
    public bool HasExpandableStrings { get; init; }

    /// <summary>是否包含脚本块 { ... }</summary>
    public bool HasScriptBlocks { get; init; }
}
