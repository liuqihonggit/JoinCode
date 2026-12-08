namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// Bash 正则检查项 — 包含检查标识、描述消息与验证函数
/// </summary>
public sealed record BashRegexCheckItem(
    BashSecurityCheckId CheckId,
    string Message,
    Func<string, BashSecurityResult> Validate);
