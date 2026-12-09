namespace JoinCode.Gui.WebHost;

/// <summary>workspaceFiles/list 响应</summary>
internal sealed class DshWorkspaceFilesListResult {
    /// <summary>请求的相对路径（回显）</summary>
    public string Path { get; set; } = "";
    /// <summary>目录条目（目录在前按名排序）</summary>
    public List<DshWorkspaceFileEntry> Entries { get; set; } = [];
    /// <summary>是否超过截断阈值</summary>
    public bool Truncated { get; set; }
}
