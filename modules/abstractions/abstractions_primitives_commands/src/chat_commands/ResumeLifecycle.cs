namespace JoinCode.Abstractions.ChatCommands;

/// <summary>
/// 主动循环生命周期的"运行/暂停/清理/重置"动作集合。
/// 适用范围: /proactive (pause/resume) + /goal (pause/resume/clear/reset) 两个命令
/// 3 个值全为运行态控制,与 ToggleAction(激活/停用 主开关)语义不同,创建独立枚举。
///
/// 使用示例:
/// - FromValue("pause")  → ResumeLifecycle.Pause
/// - FromValue("RESUME") → ResumeLifecycle.Resume (OrdinalIgnoreCase)
/// - ResumeLifecycle.Clear.ToValue() → "clear"
/// - clear 在 GoalCommand 中有 stop/off/cancel 3 个别名；reset 是独立的“同一目标回到第一步”，不是 clear 别名
/// </summary>
public enum ResumeLifecycle {
    /// <summary>暂停主动循环(保留状态,可 Resume 恢复)</summary>
    [EnumValue("pause")] Pause,

    /// <summary>恢复被暂停的主动循环</summary>
    [EnumValue("resume")] Resume,

    /// <summary>清除/停止目标(不可恢复,丢弃当前状态)</summary>
    [EnumValue("clear")] Clear,

    /// <summary>清除别名 — 等价于 clear (GoalCommand 兼容)</summary>
    [EnumValue("stop")] Stop,

    /// <summary>清除别名 — 等价于 clear (GoalCommand 兼容)</summary>
    [EnumValue("off")] Off,

    /// <summary>重置同一目标进度 — 回到第一步（GoalCommand 专属，区别于 clear 清除目标）</summary>
    [EnumValue("reset")] Reset,

    /// <summary>清除别名 — 等价于 clear (GoalCommand 兼容)</summary>
    [EnumValue("cancel")] Cancel,
}