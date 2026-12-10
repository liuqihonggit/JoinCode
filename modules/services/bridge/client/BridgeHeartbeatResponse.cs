namespace Core.Bridge;

/// <summary>
/// 心跳响应 — 对齐 TS 端 POST .../work/{id}/heartbeat 响应
/// </summary>
public sealed partial class BridgeHeartbeatResponse {
    /// <summary>是否已确认</summary>
    [JsonPropertyName("acknowledged")]
    public required bool Acknowledged { get; init; }

    /// <summary>租约延长截止时间（ISO 8601 字符串）</summary>
    [JsonPropertyName("lease_extended_until")]
    public string? LeaseExtendedUntil { get; init; }
}
