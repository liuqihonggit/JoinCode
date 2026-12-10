namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 语句 — 对应一个 pipeline（可含多个管道段命令）
/// </summary>
public sealed class PsStatement {
    /// <summary>语句类型（PipelineAst, IfStatementAst 等）</summary>
    public string StatementType { get; init; } = string.Empty;

    /// <summary>主命令列表（管道段）</summary>
    public PsCommandElement[] Commands { get; init; } = Array.Empty<PsCommandElement>();

    /// <summary>嵌套命令列表（控制流 if/foreach/while 等内部的命令）</summary>
    public PsCommandElement[] NestedCommands { get; init; } = Array.Empty<PsCommandElement>();

    /// <summary>语句级重定向</summary>
    public PsRedirection[] Redirections { get; init; } = Array.Empty<PsRedirection>();

    /// <summary>完整文本</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>安全模式（从 AST FindAll 推导）</summary>
    public PsSecurityPatterns? SecurityPatterns { get; init; }
}
