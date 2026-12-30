namespace Core.Bridge;

/// <summary>密钥轮换结果数据</summary>
public sealed class SecretRotateResultData {
    /// <summary>新密钥 ID</summary>
    [JsonPropertyName("newSecretId")]
    public required SecretId NewSecretId { get; init; }

    /// <summary>密钥名称</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }
}
