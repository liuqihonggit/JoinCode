namespace JoinCode.Gui.WebHost;

/// <summary>session/create 结果</summary>
internal sealed class DshSessionCreateResult {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>代理预设</summary>
    public string AgentPreset { get; set; } = "standard";
}
