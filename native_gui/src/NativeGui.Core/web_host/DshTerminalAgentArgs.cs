namespace JoinCode.Gui.WebHost;

/// <summary>terminal/environment、shells 参数（agentId 由协议层注入）</summary>
internal sealed class DshTerminalAgentArgs {
    /// <summary>会话 ID</summary>
    public string AgentId { get; set; } = "";
}
