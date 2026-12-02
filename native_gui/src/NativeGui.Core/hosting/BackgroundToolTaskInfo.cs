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
    string? Error);
