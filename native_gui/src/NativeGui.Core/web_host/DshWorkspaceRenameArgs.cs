namespace JoinCode.Gui.WebHost;

/// <summary>workspace/rename 参数</summary>
internal sealed class DshWorkspaceRenameArgs {
    /// <summary>目标工作区</summary>
    public string WorkspaceId { get; set; } = "";
    /// <summary>新显示名</summary>
    public string Title { get; set; } = "";
}
