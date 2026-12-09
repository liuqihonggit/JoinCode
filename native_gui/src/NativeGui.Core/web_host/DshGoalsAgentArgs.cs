namespace JoinCode.Gui.WebHost;

/// <summary>goals/get 参数（DSH 的 goals 命名空间是 agent 作用域，wire 字段为 agentId）</summary>
internal sealed class DshGoalsAgentArgs {
    /// <summary>会话（agent）ID</summary>
    public string AgentId { get; set; } = "";
}
