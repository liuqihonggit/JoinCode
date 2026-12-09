namespace JoinCode.Gui.WebHost;

/// <summary>单工作区结果（rename / insertSessionBefore）</summary>
internal sealed class DshWorkspaceResult {
    /// <summary>工作区行</summary>
    public DshWorkspaceItem Workspace { get; set; } = new();
}
