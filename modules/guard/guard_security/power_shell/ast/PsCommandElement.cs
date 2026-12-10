namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 命令元素 — 对应 CommandAst 的一个命令
/// </summary>
public sealed class PsCommandElement {
    /// <summary>命令名（已去除模块前缀和引号）</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>命令名类型：cmdlet / application / unknown</summary>
    public PsCommandNameType NameType { get; init; }

    /// <summary>所有参数（包含 -Flag 形式）</summary>
    public string[] Args { get; init; } = Array.Empty<string>();

    /// <summary>每个元素的 AST 类型（Name + Args，索引 0 = Name）</summary>
    public PsElementType[] ElementTypes { get; init; } = Array.Empty<PsElementType>();

    /// <summary>完整文本</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>重定向列表</summary>
    public PsRedirection[] Redirections { get; init; } = Array.Empty<PsRedirection>();
}
