namespace JoinCode.Gui.WebHost;

/// <summary>workspace/insertSessionBefore 参数</summary>
internal sealed class DshWorkspaceInsertSessionBeforeArgs {
    /// <summary>所属工作区</summary>
    public string WorkspaceId { get; set; } = "";
    /// <summary>要移动的会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>锚点会话</summary>
    public string? BeforeSessionId { get; set; }
}
