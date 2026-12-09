namespace JoinCode.Gui.WebHost;

/// <summary>会话日志条目（type 固定 event）</summary>
internal sealed class DshSessionRecord {
    /// <summary>固定为 event</summary>
    public string Type { get; set; } = "event";
    /// <summary>会话事件</summary>
    public DshSessionEvent Event { get; set; } = new();
}
