namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 解析错误 DTO — 对应 errors 数组项
/// </summary>
public sealed class PsAstErrorDto {
    /// <summary>错误消息</summary>
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    /// <summary>错误标识符</summary>
    [JsonPropertyName("errorId")]
    public string ErrorId { get; set; } = string.Empty;
}
