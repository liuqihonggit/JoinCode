namespace JoinCode.Gui.WebHost;

/// <summary>agentPresets/select 参数（agentId 由前端 scope 注入）</summary>
internal sealed class DshAgentPresetSelectArgs {
    /// <summary>会话/代理 ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>目标预设</summary>
    public string AgentPreset { get; set; } = "";
}
