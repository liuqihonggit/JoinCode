namespace Core.Bridge;

/// <summary>Ping 时间戳数据</summary>
public sealed record PingTimestampData {
    /// <summary>Unix 毫秒时间戳</summary>
    [JsonPropertyName("timestamp")]
    public required long Timestamp { get; init; }
}
