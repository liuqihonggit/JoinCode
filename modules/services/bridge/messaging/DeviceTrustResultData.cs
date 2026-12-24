namespace Core.Bridge;

/// <summary>设备信任结果数据</summary>
public sealed class DeviceTrustResultData {
    /// <summary>设备 ID</summary>
    [JsonPropertyName("deviceId")]
    public required DeviceId DeviceId { get; init; }

    /// <summary>是否受信任</summary>
    [JsonPropertyName("isTrusted")]
    public required bool IsTrusted { get; init; }
}
