namespace Infrastructure.Utils.Resilience;

/// <summary>
/// 不健康处置动作 — 进程连续失败达阈值后采取的操作
/// </summary>
public enum UnhealthyAction {
    /// <summary>仅记录日志，不干预进程</summary>
    [EnumValue("log_only")]
    LogOnly,
    /// <summary>杀死进程</summary>
    [EnumValue("kill")]
    Kill,
    /// <summary>杀死进程并重启</summary>
    [EnumValue("kill_and_restart")]
    KillAndRestart
}
