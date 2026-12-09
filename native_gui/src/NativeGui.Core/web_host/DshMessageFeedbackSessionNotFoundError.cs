namespace JoinCode.Gui.WebHost;

/// <summary>会话不存在错误体</summary>
internal sealed class DshMessageFeedbackSessionNotFoundError {
    /// <summary>稳定错误码</summary>
    public string Code { get; set; } = "session-not-found";
    /// <summary>目标会话</summary>
    public string SessionId { get; set; } = "";
}
