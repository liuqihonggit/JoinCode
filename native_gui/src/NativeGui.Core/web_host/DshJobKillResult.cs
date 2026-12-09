namespace JoinCode.Gui.WebHost;

/// <summary>job/kill 结果</summary>
internal sealed class DshJobKillResult {
    /// <summary>requested = 已受理停止；already-finished = 任务已结束</summary>
    public string Outcome { get; set; } = "requested";
}
