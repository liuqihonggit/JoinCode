namespace JoinCode.Gui.WebHost;

/// <summary>目录条目</summary>
internal sealed class DshDirectoryEntry {
    /// <summary>目录名</summary>
    public string Name { get; set; } = "";
    /// <summary>目录绝对路径</summary>
    public string Path { get; set; } = "";
    /// <summary>是否隐藏项（名称以 . 开头）</summary>
    public bool Hidden { get; set; }
}
