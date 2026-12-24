namespace JoinCode.Gui.WebHost;

/// <summary>workspace/insertBefore 参数（beforeWorkspaceId 省略表示追加到末尾）</summary>
internal sealed class DshWorkspaceInsertBeforeArgs {
    /// <summary>要移动的工作区</summary>
    public WorkspaceId WorkspaceId { get; set; } = WorkspaceId.Empty;
    /// <summary>锚点工作区</summary>
    public string? BeforeWorkspaceId { get; set; }
}
