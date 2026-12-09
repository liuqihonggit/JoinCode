namespace JoinCode.Gui.WebHost;

/// <summary>
/// 单文件对比（<c>GET /api/changes.diff</c>）：<c>kind=text</c> 时携带 before/after/coarse/hunks，
/// binary/oversized 只带 kind/path/display。
/// </summary>
internal sealed class DshChangesDiff {
    /// <summary>对比种类：text / binary / oversized</summary>
    public string Kind { get; set; } = "text";
    /// <summary>绝对路径</summary>
    public string Path { get; set; } = "";
    /// <summary>展示路径</summary>
    public string Display { get; set; } = "";
    /// <summary>轮次起点是否存在（text 专用）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Before { get; set; }
    /// <summary>轮次终点是否存在（text 专用）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? After { get; set; }
    /// <summary>逐行对比不可用时按整文件替换显示（text 专用）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Coarse { get; set; }
    /// <summary>对比块（binary/oversized 为空表，前端对这两种 kind 不读该字段）</summary>
    public List<DshChangesHunk> Hunks { get; set; } = [];
}
