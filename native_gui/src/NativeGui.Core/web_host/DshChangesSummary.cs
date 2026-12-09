namespace JoinCode.Gui.WebHost;

/// <summary>
/// 一轮文件改动摘要（<c>GET /api/changes.summary</c>）：<see cref="Total"/> 是改动文件数，
/// <see cref="Added"/>/<see cref="Deleted"/> 是行数合计；文件顺序与 diff 的下标一一对应。
/// </summary>
internal sealed class DshChangesSummary {
    /// <summary>轮次号</summary>
    public int Turn { get; set; }
    /// <summary>改动文件列表（diff 下标 = 该列表下标）</summary>
    public List<DshChangedFile> Files { get; set; } = [];
    /// <summary>改动文件数（前端据此选择单文件卡片/折叠列表）</summary>
    public int Total { get; set; }
    /// <summary>新增行合计</summary>
    public int Added { get; set; }
    /// <summary>删除行合计</summary>
    public int Deleted { get; set; }
    /// <summary>每个文件的完整对比（不参与 JSON；前端按 index 单独读取）</summary>
    [JsonIgnore]
    public List<DshChangesDiff> Diffs { get; set; } = [];
}
