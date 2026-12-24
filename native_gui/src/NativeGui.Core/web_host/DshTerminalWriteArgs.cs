namespace JoinCode.Gui.WebHost;

/// <summary>terminal/write 参数</summary>
internal sealed class DshTerminalWriteArgs {
    /// <summary>会话 ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>终端 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>写权限 attachment</summary>
    public AttachmentId AttachmentId { get; set; } = AttachmentId.Empty;
    /// <summary>原始输入</summary>
    public string Data { get; set; } = "";
}
