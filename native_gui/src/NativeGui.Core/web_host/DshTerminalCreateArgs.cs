namespace JoinCode.Gui.WebHost;

/// <summary>terminal/create 参数</summary>
internal sealed class DshTerminalCreateArgs {
    /// <summary>会话 ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>创建请求</summary>
    public DshTerminalCreateRequest Request { get; set; } = new();
}
