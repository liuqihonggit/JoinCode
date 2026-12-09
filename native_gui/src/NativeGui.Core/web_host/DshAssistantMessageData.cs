namespace JoinCode.Gui.WebHost;

/// <summary>assistant/message 载荷</summary>
internal sealed class DshAssistantMessageData {
    /// <summary>轮次</summary>
    public int Turn { get; set; }
    /// <summary>步骤</summary>
    public int Step { get; set; }
    /// <summary>消息体</summary>
    public DshWireMessage Message { get; set; } = new();
    /// <summary>本轮用量（引擎 Complete.Usage 投影，未报告时整键省略，TASK058 B4）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DshTurnUsage? Usage { get; set; }
    /// <summary>流式块（历史消息为空数组）</summary>
    public List<JsonElement> Stream { get; set; } = [];
}
