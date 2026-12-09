namespace JoinCode.Gui.WebHost;

/// <summary>工作区路径应用（系统文件处理器）</summary>
internal sealed class DshWorkspacePathApp {
    /// <summary>应用 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>显示名</summary>
    public string Name { get; set; } = "";
    /// <summary>是否默认处理方式</summary>
    public bool Default { get; set; }
    /// <summary>图标（无图标时为 null，协议要求字段存在）</summary>
    public string? Icon { get; set; }
}
