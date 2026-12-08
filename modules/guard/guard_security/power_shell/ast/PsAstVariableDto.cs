namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 变量引用 DTO — 对应 variables 数组项
/// </summary>
public sealed class PsAstVariableDto {
    /// <summary>变量路径</summary>
    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    /// <summary>是否 splatting 变量</summary>
    [JsonPropertyName("isSplatted")]
    public bool IsSplatted { get; set; }
}
