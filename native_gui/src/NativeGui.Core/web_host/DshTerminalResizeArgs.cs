namespace JoinCode.Gui.WebHost;

/// <summary>terminal/resize 参数</summary>
internal sealed class DshTerminalResizeArgs {
    /// <summary>会话 ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>终端 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>写权限 attachment</summary>
    public AttachmentId AttachmentId { get; set; } = AttachmentId.Empty;
    /// <summary>列数</summary>
    public int Cols { get; set; }
    /// <summary>行数</summary>
    public int Rows { get; set; }
}
