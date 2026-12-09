namespace JoinCode.Gui.WebHost;

/// <summary>消息反馈持久化文档</summary>
internal sealed class DshMessageFeedbackDocument {
    /// <summary>会话 ID → 消息 ID → 反馈</summary>
    public Dictionary<string, Dictionary<string, DshMessageFeedbackItem>> Sessions { get; set; } = new(StringComparer.Ordinal);
}
