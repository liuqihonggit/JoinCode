namespace JoinCode.Gui.WebHost;

/// <summary>会话事件（seq 单调递增；data 为事件载荷，保持 JSON 原样透传）</summary>
internal sealed class DshSessionEvent {
    /// <summary>事件类型（如 user/message）</summary>
    public string Type { get; set; } = "";
    /// <summary>事件序号</summary>
    public long Seq { get; set; }
    /// <summary>事件时间（毫秒时间戳）</summary>
    public long Time { get; set; }
    /// <summary>事件载荷</summary>
    public JsonElement Data { get; set; }
    /// <summary>会话表面操作（消息类事件为 append，其余不输出）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SurfaceOp { get; set; }
}
