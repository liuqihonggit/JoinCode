namespace JoinCode.Gui.WebHost;

/// <summary>轮次结束原因</summary>
internal sealed class DshTurnEndReason {
    /// <summary>原因类型（completed / error / aborted）</summary>
    public string Kind { get; set; } = "completed";
    /// <summary>错误详情（仅 kind=error）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DshTurnEndError? Error { get; set; }
    /// <summary>取消原因（仅 kind=aborted）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DshTurnEndCancelCause? Reason { get; set; }
}
