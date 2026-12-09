namespace JoinCode.Gui.WebHost;

/// <summary>messageFeedback/put 参数（request 信封内）</summary>
internal sealed class DshMessageFeedbackPutArgs {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>目标助手消息 ID</summary>
    public string MessageId { get; set; } = "";
    /// <summary>评价（positive / negative）</summary>
    public string Rating { get; set; } = "";
    /// <summary>补充说明</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }
    /// <summary>问题分类</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; set; }
    /// <summary>调用方观察到的版本；null 表示期望新建</summary>
    public string? IfVersion { get; set; }
}
