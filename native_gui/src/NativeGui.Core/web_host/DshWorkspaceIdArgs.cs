namespace JoinCode.Gui.WebHost;

/// <summary>按 workspaceId 定位的参数</summary>
internal sealed class DshWorkspaceIdArgs {
    /// <summary>目标工作区</summary>
    public WorkspaceId WorkspaceId { get; set; } = WorkspaceId.Empty;
}
