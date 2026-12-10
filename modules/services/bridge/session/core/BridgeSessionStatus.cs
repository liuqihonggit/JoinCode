namespace Core.Bridge;

/// <summary>
/// Bridge 会话状态枚举
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<BridgeSessionStatus>))]
public enum BridgeSessionStatus {
    /// <summary>活跃状态 - 会话正在使用</summary>
    [EnumValue("active")] Active,

    /// <summary>空闲状态 - 会话无活动但未关闭</summary>
    [EnumValue("idle")] Idle,

    /// <summary>挂起状态 - 会话暂停，可恢复</summary>
    [EnumValue("suspended")] Suspended,

    /// <summary>已关闭状态 - 会话已终止</summary>
    [EnumValue("closed")] Closed
}
