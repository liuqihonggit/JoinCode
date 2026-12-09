namespace JoinCode.Gui.WebHost;

/// <summary>workspace/create 结果</summary>
internal sealed class DshWorkspaceCreateResult {
    /// <summary>工作区行</summary>
    public DshWorkspaceItem Workspace { get; set; } = new();
    /// <summary>是否新建（false 表示该路径已存在工作区）</summary>
    public bool Created { get; set; }
}
