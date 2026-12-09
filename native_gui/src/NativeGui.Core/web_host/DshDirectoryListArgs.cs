namespace JoinCode.Gui.WebHost;

/// <summary>directoryPicker/list 参数（path 可省略，省略时从主目录开始）</summary>
internal sealed class DshDirectoryListArgs {
    /// <summary>目标目录绝对路径</summary>
    public string? Path { get; set; }
}
