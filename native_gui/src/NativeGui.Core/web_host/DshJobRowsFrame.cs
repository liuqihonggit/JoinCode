namespace JoinCode.Gui.WebHost;

/// <summary>job/list 帧：任务花名册快照</summary>
internal sealed class DshJobRowsFrame {
    /// <summary>固定 rows</summary>
    public string Type { get; set; } = "rows";
    /// <summary>当前可见任务</summary>
    public List<DshJobView> Jobs { get; set; } = [];
}
