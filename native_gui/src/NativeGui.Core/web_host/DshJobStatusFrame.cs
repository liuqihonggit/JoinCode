namespace JoinCode.Gui.WebHost;

/// <summary>job/follow 终态帧</summary>
internal sealed class DshJobStatusFrame {
    /// <summary>固定 status</summary>
    public string Type { get; set; } = "status";
    /// <summary>终态任务投影</summary>
    public DshJobView Job { get; set; } = new();
}
