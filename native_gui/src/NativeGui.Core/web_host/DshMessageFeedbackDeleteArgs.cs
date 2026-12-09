namespace JoinCode.Gui.WebHost;

/// <summary>messageFeedback/delete 参数（request 信封内）</summary>
internal sealed class DshMessageFeedbackDeleteArgs {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>目标助手消息 ID</summary>
    public string MessageId { get; set; } = "";
    /// <summary>调用方观察到的版本</summary>
    public string? IfVersion { get; set; }
}
