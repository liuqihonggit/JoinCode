namespace JoinCode.Gui.WebHost;

/// <summary>job/follow 首帧</summary>
internal sealed class DshJobOpenedFrame {
    /// <summary>固定 opened</summary>
    public string Type { get; set; } = "opened";
    /// <summary>任务投影</summary>
    public DshJobView Job { get; set; } = new();
    /// <summary>本次跟随起点（字节偏移）</summary>
    public long From { get; set; }
}
