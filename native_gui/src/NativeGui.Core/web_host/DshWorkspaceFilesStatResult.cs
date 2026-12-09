namespace JoinCode.Gui.WebHost;

/// <summary>workspaceFiles/stat 响应</summary>
internal sealed class DshWorkspaceFilesStatResult {
    /// <summary>绝对路径</summary>
    public string AbsolutePath { get; set; } = "";
    /// <summary>版本</summary>
    public string Version { get; set; } = "";
}
