namespace JoinCode.Gui.Hosting;

/// <summary>
/// 后台工具任务快照 — 托管工具调用（Pending）在运行面板上的展示单元（ADR 0173 §8.7 风险 3）。
/// <para>与 <see cref="BackgroundAgentInfo"/> 分开：工具任务没有对话/活动流，只有工具名、状态与耗时。</para>
/// </summary>
public sealed record BackgroundToolTaskInfo(
    string TaskId,
    string ToolName,
    string GroupId,
    ToolTaskStatus State,
    DateTime StartedAt,
    TimeSpan Elapsed,
    string? Error) {
    /// <summary>
    /// 其中系统睡眠/挂起时长（ADR 0177）— 不参与 <see cref="Elapsed"/>，只用于面板解释
    /// <para>用户睡醒看到"已运行 3 小时"会以为要超时了，实际活跃可能只走了几分钟；
    /// 面板必须把这段时间单独说出来，而不是让他自己猜。</para>
    /// </summary>
    public TimeSpan Suspended { get; init; }
}
