namespace JoinCode.Gui.WebHost;

/// <summary>版本冲突错误体（current 必须显式输出，可能为 null）</summary>
internal sealed class DshMessageFeedbackVersionConflictError {
    /// <summary>稳定错误码</summary>
    public string Code { get; set; } = "version-conflict";
    /// <summary>当前落盘条目</summary>
    public DshMessageFeedbackItem? Current { get; set; }
}
