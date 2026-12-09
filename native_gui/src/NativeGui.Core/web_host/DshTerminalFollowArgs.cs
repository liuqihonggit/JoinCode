namespace JoinCode.Gui.WebHost;

/// <summary>terminal/follow 参数</summary>
internal sealed class DshTerminalFollowArgs {
    /// <summary>会话 ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>终端 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>本次 attachment 标识（取得写权限）</summary>
    public string AttachmentId { get; set; } = "";
}
