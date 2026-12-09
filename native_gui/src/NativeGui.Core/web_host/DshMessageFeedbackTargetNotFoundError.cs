namespace JoinCode.Gui.WebHost;

/// <summary>目标消息不存在错误体</summary>
internal sealed class DshMessageFeedbackTargetNotFoundError {
    /// <summary>稳定错误码</summary>
    public string Code { get; set; } = "target-not-found";
    /// <summary>目标会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>目标消息</summary>
    public string MessageId { get; set; } = "";
}
