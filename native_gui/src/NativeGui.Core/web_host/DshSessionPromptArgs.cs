namespace JoinCode.Gui.WebHost;

/// <summary>session/prompt 参数（前端发送一条用户输入）</summary>
internal sealed class DshSessionPromptArgs {
    /// <summary>本次提交身份（用户消息事件的 source.rpcId 必须回填它，前端据此撤掉本地待发气泡）</summary>
    public RequestId RequestId { get; set; } = RequestId.Empty;
    /// <summary>目标会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>提交方式（queue = 排队，steer = 打断当前轮）</summary>
    public string Mode { get; set; } = "queue";
    /// <summary>输入内容块</summary>
    public List<DshPromptContent> Content { get; set; } = [];
    /// <summary>客户端时区（可选，宿主当前不消费）</summary>
    public string? ClientTimeZone { get; set; }
}
