namespace JoinCode.Gui.WebHost;

/// <summary>记录成功值</summary>
internal sealed class DshSessionFeedbackRecordValue {
    /// <summary>已写入会话日志（未落盘）</summary>
    public bool Recorded { get; set; } = true;
}
