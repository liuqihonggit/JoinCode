namespace JoinCode.Gui.WebHost;

/// <summary>subagents/prompt 结果</summary>
internal sealed class DshSubagentPromptReceipt {
    /// <summary>消息 ID（宿主以 requestId 回显，便于前端对齐乐观条目）</summary>
    public string MessageId { get; set; } = "";
}
