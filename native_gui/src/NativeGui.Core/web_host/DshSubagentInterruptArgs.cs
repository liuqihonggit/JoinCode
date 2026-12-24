namespace JoinCode.Gui.WebHost;

/// <summary>subagents/interruptByParent 参数</summary>
internal sealed class DshSubagentInterruptArgs {
    /// <summary>子会话 ID</summary>
    public SessionId ChildSessionId { get; set; } = SessionId.Empty;
    /// <summary>父会话 ID</summary>
    public SessionId ParentSessionId { get; set; } = SessionId.Empty;
    /// <summary>中断模式（协议固定 continuable）</summary>
    public string Mode { get; set; } = "continuable";
}
