namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// 安全标志 — 从 AST 推导的安全相关标记
/// </summary>
public sealed class PsSecurityFlags {
    /// <summary>是否包含子表达式</summary>
    public bool HasSubExpressions { get; init; }

    /// <summary>是否包含脚本块</summary>
    public bool HasScriptBlocks { get; init; }

    /// <summary>是否包含 splatting 变量 @var</summary>
    public bool HasSplatting { get; init; }

    /// <summary>是否包含可展开字符串</summary>
    public bool HasExpandableStrings { get; init; }

    /// <summary>是否包含成员调用</summary>
    public bool HasMemberInvocations { get; init; }

    /// <summary>是否包含赋值语句</summary>
    public bool HasAssignments { get; init; }

    /// <summary>是否包含 stop-parsing token (--%)</summary>
    public bool HasStopParsing { get; init; }
}
