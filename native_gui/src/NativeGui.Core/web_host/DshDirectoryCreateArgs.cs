namespace JoinCode.Gui.WebHost;

/// <summary>directoryPicker/createDirectory 参数（平铺 wire：path + name）</summary>
internal sealed class DshDirectoryCreateArgs {
    /// <summary>父目录绝对路径</summary>
    public string Path { get; set; } = "";
    /// <summary>单段目录名</summary>
    public string Name { get; set; } = "";
}
