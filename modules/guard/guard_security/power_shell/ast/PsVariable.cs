namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// 变量引用
/// </summary>
public sealed record PsVariable(string Path, bool IsSplatted);
