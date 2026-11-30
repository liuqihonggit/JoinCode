namespace JoinCode.Gui.WebHost;

/// <summary>文件树条目</summary>
internal sealed class DshWorkspaceFileEntry {
    /// <summary>名称（不含路径）</summary>
    public string Name { get; set; } = "";
    /// <summary>类型（file/directory/other）</summary>
    public string Type { get; set; } = "file";
    /// <summary>字节数（文件可选）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Size { get; set; }
}
/// <summary>workspace/follow 基线</summary>
internal sealed class DshWorkspaceBaseline {
    /// <summary>固定为 baseline</summary>
    public string Type { get; set; } = "baseline";
    /// <summary>基线值</summary>
    public DshWorkspaceBaselineValue Value { get; set; } = new();
}
/// <summary>workspace 基线值</summary>
internal sealed class DshWorkspaceBaselineValue {
    /// <summary>工作区列表</summary>
    public List<DshWorkspaceItem> Items { get; set; } = [];
    /// <summary>归档会话</summary>
    public List<string> ArchivedSessionIds { get; set; } = [];
    /// <summary>置顶会话</summary>
    public List<string> PinnedSessionIds { get; set; } = [];
}
/// <summary>工作区条目</summary>
internal sealed class DshWorkspaceItem {
    /// <summary>工作区 ID</summary>
    public string WorkspaceId { get; set; } = "";
    /// <summary>路径</summary>
    public string Path { get; set; } = "";
    /// <summary>标题</summary>
    public string Title { get; set; } = "";
    /// <summary>会话 ID 列表</summary>
    public List<string> SessionIds { get; set; } = [];
    /// <summary>创建时间</summary>
    public string CreatedAt { get; set; } = "";
    /// <summary>更新时间</summary>
    public string UpdatedAt { get; set; } = "";
}
/// <summary>workspace/create 参数</summary>
internal sealed class DshWorkspacePathArgs {
    /// <summary>要纳入工作区的绝对路径</summary>
    public string Path { get; set; } = "";
}
/// <summary>workspace/create 结果</summary>
internal sealed class DshWorkspaceCreateResult {
    /// <summary>工作区行</summary>
    public DshWorkspaceItem Workspace { get; set; } = new();
    /// <summary>是否新建（false 表示该路径已存在工作区）</summary>
    public bool Created { get; set; }
}
/// <summary>按 workspaceId 定位的参数</summary>
internal sealed class DshWorkspaceIdArgs {
    /// <summary>目标工作区</summary>
    public string WorkspaceId { get; set; } = "";
}
/// <summary>workspace/rename 参数</summary>
internal sealed class DshWorkspaceRenameArgs {
    /// <summary>目标工作区</summary>
    public string WorkspaceId { get; set; } = "";
    /// <summary>新显示名</summary>
    public string Title { get; set; } = "";
}
/// <summary>workspace/insertBefore 参数（beforeWorkspaceId 省略表示追加到末尾）</summary>
internal sealed class DshWorkspaceInsertBeforeArgs {
    /// <summary>要移动的工作区</summary>
    public string WorkspaceId { get; set; } = "";
    /// <summary>锚点工作区</summary>
    public string? BeforeWorkspaceId { get; set; }
}
/// <summary>workspace/insertSessionBefore 参数</summary>
internal sealed class DshWorkspaceInsertSessionBeforeArgs {
    /// <summary>所属工作区</summary>
    public string WorkspaceId { get; set; } = "";
    /// <summary>要移动的会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>锚点会话</summary>
    public string? BeforeSessionId { get; set; }
}
/// <summary>单工作区结果（rename / insertSessionBefore）</summary>
internal sealed class DshWorkspaceResult {
    /// <summary>工作区行</summary>
    public DshWorkspaceItem Workspace { get; set; } = new();
}
/// <summary>工作区顺序结果</summary>
internal sealed class DshWorkspaceOrderResult {
    /// <summary>完整顺序</summary>
    public List<string> WorkspaceIds { get; set; } = [];
}
/// <summary>workspace/delete 结果</summary>
internal sealed class DshWorkspaceDeletedResult {
    /// <summary>固定成功标记</summary>
    public bool Deleted { get; set; } = true;
}
