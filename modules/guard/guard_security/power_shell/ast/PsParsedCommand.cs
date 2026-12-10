namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS AST 解析结果 — 通过 spawn pwsh 子进程解析，JSON 反序列化填充
/// 对齐 TS: ParsedPowerShellCommand
/// </summary>
public sealed class PsParsedCommand {
    /// <summary>是否解析成功（无语法错误）</summary>
    public bool Valid { get; init; }

    /// <summary>原始命令文本</summary>
    public string OriginalCommand { get; init; } = string.Empty;

    /// <summary>解析错误</summary>
    public PsParseError[] Errors { get; init; } = Array.Empty<PsParseError>();

    /// <summary>是否包含 stop-parsing token (--%)</summary>
    public bool HasStopParsing { get; init; }

    /// <summary>所有 .NET 类型字面量（TypeExpressionAst + TypeConstraintAst）</summary>
    public string[] TypeLiterals { get; init; } = Array.Empty<string>();

    /// <summary>是否包含 using 语句（using module/assembly）</summary>
    public bool HasUsingStatements { get; init; }

    /// <summary>是否包含 #Requires 指令</summary>
    public bool HasScriptRequirements { get; init; }

    /// <summary>所有语句</summary>
    public PsStatement[] Statements { get; init; } = Array.Empty<PsStatement>();

    /// <summary>所有变量引用</summary>
    public PsVariable[] Variables { get; init; } = Array.Empty<PsVariable>();

    /// <summary>安全标志（从 AST 推导）</summary>
    public PsSecurityFlags? SecurityFlags { get; init; }
}
