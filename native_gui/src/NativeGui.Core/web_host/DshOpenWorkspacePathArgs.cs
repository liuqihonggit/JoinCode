namespace JoinCode.Gui.WebHost;

/// <summary>session/openWorkspacePath 参数</summary>
internal sealed class DshOpenWorkspacePathArgs {
    /// <summary>仅 reveal 时在文件管理器中选中</summary>
    public string? Action { get; set; }
    /// <summary>指定打开方式（工作区路径应用 ID）</summary>
    public string? Application { get; set; }
    /// <summary>目标路径</summary>
    public string Path { get; set; } = "";
}
