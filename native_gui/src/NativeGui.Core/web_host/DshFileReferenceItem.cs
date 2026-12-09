namespace JoinCode.Gui.WebHost;

/// <summary>@ 文件引用候选</summary>
internal sealed class DshFileReferenceItem {
    /// <summary>相对工作目录的路径（正斜杠）</summary>
    public string Path { get; set; } = "";
    /// <summary>file / directory</summary>
    public string Kind { get; set; } = "file";
}
