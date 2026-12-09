namespace JoinCode.Gui.WebHost;

/// <summary>流帧的结算：committed 指向已落盘的助手消息事件，abandoned 表示本轮作废</summary>
internal sealed class DshAssistantStreamOutcome {
    /// <summary>结算类型（committed / abandoned）</summary>
    public string Kind { get; set; } = "abandoned";
    /// <summary>落盘事件类型（committed 时固定 assistant/message）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EventType { get; set; }
    /// <summary>落盘事件序号（committed 时必须等于 assistant/message 的 seq）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Seq { get; set; }
}
