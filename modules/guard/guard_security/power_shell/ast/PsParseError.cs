namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 解析错误 — 对齐 TS ParseError
/// </summary>
public sealed class PsParseError {
    /// <summary>错误消息</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>错误标识符</summary>
    public string ErrorId { get; init; } = string.Empty;
}
