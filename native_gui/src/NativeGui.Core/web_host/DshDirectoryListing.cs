namespace JoinCode.Gui.WebHost;

/// <summary>目录浏览结果（只含子目录；隐藏项保留并打标）</summary>
internal sealed class DshDirectoryListing {
    /// <summary>当前目录绝对路径</summary>
    public string Path { get; set; } = "";
    /// <summary>主目录绝对路径</summary>
    public string Home { get; set; } = "";
    /// <summary>从根到当前目录的面包屑</summary>
    public List<DshDirectoryCrumb> Crumbs { get; set; } = [];
    /// <summary>子目录条目（按名称升序，最多 1000 条）</summary>
    public List<DshDirectoryEntry> Entries { get; set; } = [];
    /// <summary>条目是否被上限截断</summary>
    public bool Truncated { get; set; }
}
