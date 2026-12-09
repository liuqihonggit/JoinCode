namespace JoinCode.Gui.WebHost;

/// <summary>terminal/{close,rename} 参数</summary>
internal sealed class DshTerminalIdArgs {
    /// <summary>会话 ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>终端 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>新标题（rename 用）</summary>
    public string? Title { get; set; }
}
