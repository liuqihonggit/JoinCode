namespace JoinCode.Gui.WebHost;

/// <summary>改动文件摘要条目：path 为规范化绝对路径，display 为相对 cwd 的展示路径。</summary>
internal sealed class DshChangedFile {
    /// <summary>绝对路径（打开/预览用）</summary>
    public string Path { get; set; } = "";
    /// <summary>展示路径（cwd 内为相对路径）</summary>
    public string Display { get; set; } = "";
    /// <summary>新增行数</summary>
    public int Added { get; set; }
    /// <summary>删除行数</summary>
    public int Deleted { get; set; }
    /// <summary>二进制文件（前端只接受 true 或字段缺失）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Binary { get; set; }
    /// <summary>超过对比上限（前端只接受 true 或字段缺失）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Oversized { get; set; }
}
