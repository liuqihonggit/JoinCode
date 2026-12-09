namespace JoinCode.Gui.WebHost;

/// <summary>workspaceFiles 四方法共用参数（前端 lookup 字段 workspaceFileScopeId 即 sessionId）</summary>
internal sealed class DshWorkspaceFilesArgs {
    /// <summary>会话 ID（文件树根 = 会话 cwd）</summary>
    public string WorkspaceFileScopeId { get; set; } = "";
    /// <summary>相对路径（空 = 根目录）</summary>
    public string Path { get; set; } = "";
}
