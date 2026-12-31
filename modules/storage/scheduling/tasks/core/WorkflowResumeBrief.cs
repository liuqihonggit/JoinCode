namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流断点恢复判定 — 对齐 Claude Code 2.1.345：<c>/workflows resume</c> 按快照跳过已完成 / 已跳过的步骤，
/// 从失败或被中止的步骤继续。
/// </summary>
/// <param name="HasCheckpoint">是否存在断点快照（上次运行留下断点）。</param>
/// <param name="RestorableCount">快照里已完成 / 已跳过、可直接跳过的步骤数。</param>
/// <param name="TotalCount">工作流定义的步骤总数。</param>
/// <param name="NextStepId">按定义顺序第一个要执行的步骤 ID；全部完成时为 null。</param>
/// <param name="AllDone">定义里的步骤是否都已处于已完成 / 已跳过。</param>
public sealed record WorkflowResumeBrief(bool HasCheckpoint, int RestorableCount, int TotalCount, string? NextStepId, bool AllDone) {
    /// <summary>根据工作流定义与断点快照计算恢复计划；无快照或快照为空时 <see cref="HasCheckpoint"/> 为 false。</summary>
    /// <param name="definition">工作流定义。</param>
    /// <param name="snapshot">断点快照；没有断点时为 null。</param>
    /// <returns>恢复计划。</returns>
    public static WorkflowResumeBrief Describe(WorkflowDefinition definition, WorkflowSnapshot? snapshot) {
        var total = definition.Steps.Count;
        if (snapshot is null || snapshot.StepStates.Count == 0) {
            return new WorkflowResumeBrief(false, 0, total, null, false);
        }

        var restorable = definition.Steps
            .Where(step => snapshot.StepStates.TryGetValue(step.StepId.Value, out var state)
                && state is StepState.Completed or StepState.Skipped)
            .Select(step => step.StepId.Value)
            .ToHashSet(StringComparer.Ordinal);
        var next = definition.Steps.FirstOrDefault(step => !restorable.Contains(step.StepId.Value));
        return new WorkflowResumeBrief(true, restorable.Count, total, next?.StepId.Value, next is null);
    }
}
