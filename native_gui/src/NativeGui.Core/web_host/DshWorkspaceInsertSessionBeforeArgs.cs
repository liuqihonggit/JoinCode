namespace JoinCode.Gui.WebHost;

/// <summary>workspace/insertSessionBefore 参数</summary>
internal sealed class DshWorkspaceInsertSessionBeforeArgs {
    /// <summary>所属工作区</summary>
    public WorkspaceId WorkspaceId { get; set; } = WorkspaceId.Empty;
    /// <summary>要移动的会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>锚点会话</summary>
    public SessionId? BeforeSessionId { get; set; }
}
