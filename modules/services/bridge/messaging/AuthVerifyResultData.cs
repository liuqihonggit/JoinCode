namespace Core.Bridge;

/// <summary>认证验证结果数据</summary>
public sealed class AuthVerifyResultData {
    /// <summary>客户端 ID</summary>
    [JsonPropertyName("clientId")]
    public required ClientId ClientId { get; init; }

    /// <summary>是否验证通过</summary>
    [JsonPropertyName("isValid")]
    public required bool IsValid { get; init; }
}
