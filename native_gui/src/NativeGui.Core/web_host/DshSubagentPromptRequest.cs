namespace JoinCode.Gui.WebHost;

/// <summary>subagents/prompt 参数体（wire=request）</summary>
internal sealed class DshSubagentPromptRequest {
    /// <summary>调用方请求 ID（回显为 messageId）</summary>
    public RequestId RequestId { get; set; } = RequestId.Empty;
    /// <summary>父会话 ID</summary>
    public SessionId ParentSessionId { get; set; } = SessionId.Empty;
    /// <summary>子会话 ID</summary>
    public SessionId ChildSessionId { get; set; } = SessionId.Empty;
    /// <summary>投递模式（协议固定 continuable）</summary>
    public string Mode { get; set; } = "continuable";
    /// <summary>投递语义（queue / steer）</summary>
    public string Delivery { get; set; } = "queue";
    /// <summary>内容块</summary>
    public List<DshSubagentContentPart> Content { get; set; } = [];
    /// <summary>客户端时区（可选，宿主忽略）</summary>
    public string? ClientTimeZone { get; set; }
}
