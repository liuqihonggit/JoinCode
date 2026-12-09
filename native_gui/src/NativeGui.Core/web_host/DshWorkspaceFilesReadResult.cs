namespace JoinCode.Gui.WebHost;

/// <summary>workspaceFiles/read 响应</summary>
internal sealed class DshWorkspaceFilesReadResult {
    /// <summary>文本起始偏移（v1 恒 0）</summary>
    public int Offset { get; set; }
    /// <summary>文本内容</summary>
    public string Text { get; set; } = "";
    /// <summary>行数</summary>
    public int Lines { get; set; }
    /// <summary>是否读到末尾</summary>
    public bool Eof { get; set; }
    /// <summary>绝对路径</summary>
    public string AbsolutePath { get; set; } = "";
    /// <summary>版本（size-mtime 合成，前端透传比较失效）</summary>
    public string Version { get; set; } = "";
}
