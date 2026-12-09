namespace JoinCode.Gui.WebHost;

/// <summary>目录面包屑</summary>
internal sealed class DshDirectoryCrumb {
    /// <summary>显示名</summary>
    public string Name { get; set; } = "";
    /// <summary>跳转路径</summary>
    public string Path { get; set; } = "";
    /// <summary>是否隐藏项</summary>
    public bool Hidden { get; set; }
}
