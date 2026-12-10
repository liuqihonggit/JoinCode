namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// 重定向信息
/// </summary>
public sealed record PsRedirection(string Operator, string Target, bool IsMerging);
