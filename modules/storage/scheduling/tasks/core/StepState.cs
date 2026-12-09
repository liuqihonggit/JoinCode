namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流步骤状态枚举。
/// </summary>
public enum StepState {
    /// <summary>待执行。</summary>
    [EnumValue("pending")] Pending,
    /// <summary>执行中。</summary>
    [EnumValue("running")] Running,
    /// <summary>已完成。</summary>
    [EnumValue("completed")] Completed,
    /// <summary>执行失败。</summary>
    [EnumValue("failed")] Failed,
    /// <summary>已跳过。</summary>
    [EnumValue("skipped")] Skipped
}
