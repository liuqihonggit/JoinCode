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
