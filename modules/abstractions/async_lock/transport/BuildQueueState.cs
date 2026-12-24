namespace Core.Utils;

/// <summary>
/// 编译队列状态 — 全局编译队列的快照。
/// </summary>
public sealed record BuildQueueState {
    /// <summary>排队中的编译任务数。</summary>
    public int PendingCount { get; init; }

    /// <summary>正在执行的编译任务数（全局串行，最多 1）。</summary>
    public int RunningCount { get; init; }

    /// <summary>排队中的任务摘要（进程 ID + 任务 ID）。</summary>
    public required IReadOnlyList<RequestId> PendingTasks { get; init; }
}
