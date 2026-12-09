namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流步骤失败处理策略枚举。
/// </summary>
public enum WorkflowStepOnFailure {
    /// <summary>停止 — 失败即终止整个工作流。</summary>
    [EnumValue("stop")]
    Stop,
    /// <summary>跳过 — 标记为 Skipped 并继续后续步骤。</summary>
    [EnumValue("skip")]
    Skip,
    /// <summary>重试 — 按指数退避重试,达到上限后停止。</summary>
    [EnumValue("retry")]
    Retry,
    /// <summary>继续 — 忽略失败,继续执行后续步骤。</summary>
    [EnumValue("continue")]
    Continue,
}
