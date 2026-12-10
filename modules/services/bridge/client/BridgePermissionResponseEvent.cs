namespace Core.Bridge;

/// <summary>
/// 权限响应事件 — 对齐 TS 端 POST /v1/sessions/{id}/events
/// </summary>
public sealed partial class BridgePermissionResponseEvent {
    /// <summary>事件类型</summary>
    [JsonPropertyName("event_type")]
    public required string EventType { get; init; }

    /// <summary>行为</summary>
    [JsonPropertyName("behavior")]
    public required string Behavior { get; init; }

    /// <summary>更新后的输入</summary>
    [JsonPropertyName("updated_input")]
    public string? UpdatedInput { get; init; }

    /// <summary>消息</summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }
}
