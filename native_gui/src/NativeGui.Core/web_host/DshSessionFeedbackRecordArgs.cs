namespace JoinCode.Gui.WebHost;

/// <summary>sessionFeedback/record 参数（request 信封内）</summary>
internal sealed class DshSessionFeedbackRecordArgs {
    /// <summary>目标会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>用户备注（前后空白丢弃，空串视同未提供）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
    /// <summary>反馈分类（DSH 分类词汇，可省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; set; }
}
