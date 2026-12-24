namespace Core.Bridge;

/// <summary>密钥验证结果数据</summary>
public sealed class SecretValidateResultData {
    /// <summary>密钥 ID</summary>
    [JsonPropertyName("secretId")]
    public required SecretId SecretId { get; init; }

    /// <summary>是否验证通过</summary>
    [JsonPropertyName("isValid")]
    public required bool IsValid { get; init; }
}
