namespace Core.Context.Compact;

/// <summary>压缩管线作用域（DSG085）— 请求级只影响本次发给模型的消息，持久化级改写会话窗口或档案。</summary>
public enum CompactionScope {
    /// <summary>请求级：每轮组装模型消息时执行，不落盘、不改写规范历史。</summary>
    Request,
    /// <summary>持久化级：写索引/档案或切换会话窗口。</summary>
    Persisted
}

/// <summary>压缩算子种类（DSG085）。</summary>
public enum CompactionStageKind {
    /// <summary>请求级微压缩：清理旧工具结果。</summary>
    Microcompact,
    /// <summary>MapReduce 分块折叠 + map 索引 + 可选检索指针。</summary>
    ChunkMapReduce,
    /// <summary>交接文档 + 硬切窗口。</summary>
    Handoff,
    /// <summary>宿主既有单发摘要（仅计划声明，由原链路执行）。</summary>
    LegacySummary
}

/// <summary>单个压缩算子的执行状态。</summary>
public enum CompactionStageStatus {
    /// <summary>已生效。</summary>
    Applied,
    /// <summary>按条件跳过（未达到条件、影子模式未切窗等）。</summary>
    Skipped,
    /// <summary>执行失败或未通过机械校验。</summary>
    Failed
}

/// <summary>压缩算子的不可变描述（DSG085）— 计划目录、管线装配与诊断展示共用。</summary>
public sealed record CompactionStageDescriptor {
    /// <summary>稳定算子标识（如 microcompact / chunk-map-reduce / handoff / legacy-summary）。</summary>
    public required string Id { get; init; }
    /// <summary>算子种类。</summary>
    public required CompactionStageKind Kind { get; init; }
    /// <summary>作用域。</summary>
    public required CompactionScope Scope { get; init; }
    /// <summary>执行顺序（升序）。</summary>
    public required int Order { get; init; }
    /// <summary>诊断与状态展示名称。</summary>
    public required string DisplayName { get; init; }
    /// <summary>是否需要调用模型。</summary>
    public bool RequiresModel { get; init; }
    /// <summary>是否可能切换会话窗口。</summary>
    public bool MaySwitchWindow { get; init; }
    /// <summary>是否可能注入按需检索指针（如 recall_map）。</summary>
    public bool InjectsRecallPointers { get; init; }
    /// <summary>是否由宿主既有链路执行（不在持久化管线内执行）。</summary>
    public bool HostExecuted { get; init; }
}

/// <summary>单个算子的执行追踪条目。</summary>
public sealed record CompactionStageTraceEntry {
    /// <summary>算子标识。</summary>
    public required StageId StageId { get; init; }
    /// <summary>执行状态。</summary>
    public required CompactionStageStatus Status { get; init; }
    /// <summary>执行前估算 token（未知为 0）。</summary>
    public int TokensBefore { get; init; }
    /// <summary>执行后估算 token（未知为 0）。</summary>
    public int TokensAfter { get; init; }
    /// <summary>机械恢复的保护钉数量。</summary>
    public int RestoredAnchors { get; init; }
    /// <summary>补充说明（影子记录、失败原因等）。</summary>
    public string? Detail { get; init; }
}

/// <summary>压缩计划描述 — 预设或自定义算子链的不可变快照。</summary>
public sealed record CompactionPlanSpec {
    /// <summary>计划标识（通常与策略名一致）。</summary>
    public required string Id { get; init; }
    /// <summary>显示名称。</summary>
    public required string DisplayName { get; init; }
    /// <summary>计划包含的算子描述（按作用域与顺序排列）。</summary>
    public required IReadOnlyList<CompactionStageDescriptor> Stages { get; init; }

    /// <summary>按作用域筛选并按顺序排序的算子描述。</summary>
    /// <param name="scope">目标作用域。</param>
    /// <returns>算子描述列表。</returns>
    public IReadOnlyList<CompactionStageDescriptor> For(CompactionScope scope) =>
        Stages.Where(stage => stage.Scope == scope).OrderBy(stage => stage.Order).ToList();

    /// <summary>链文本（如 <c>microcompact[request] → chunk-map-reduce[persisted]</c>）。</summary>
    public string ChainText => string.Join(" → ", Stages
        .OrderBy(stage => stage.Scope)
        .ThenBy(stage => stage.Order)
        .Select(stage => $"{stage.DisplayName}[{(stage.Scope == CompactionScope.Request ? "request" : "persisted")}]"));
}

/// <summary>DSG085 机械不变量 — 管线在提交前检查的基本结构约束。</summary>
public static class CompactionInvariants {
    /// <summary>微压缩不得改变消息条数与角色序列（只替换旧工具结果内容，不删除消息）。</summary>
    /// <param name="before">变换前消息。</param>
    /// <param name="after">变换后消息。</param>
    /// <param name="failureReason">失败原因；通过为 null。</param>
    /// <returns>通过返回 true。</returns>
    public static bool ValidateMicrocompactShape(
        IReadOnlyList<ApiMessage> before,
        IReadOnlyList<ApiMessage> after,
        out string? failureReason) {
        if (before.Count != after.Count) {
            failureReason = $"microcompact 改变消息条数: {before.Count} → {after.Count}";
            return false;
        }
        for (var i = 0; i < before.Count; i++) {
            if (before[i].Role != after[i].Role) {
                failureReason = $"microcompact 改变消息角色: index={i} {before[i].Role} → {after[i].Role}";
                return false;
            }
        }
        failureReason = null;
        return true;
    }

    /// <summary>比较请求消息的角色与内容是否逐条一致（用于判定是否真实发生变换）。</summary>
    /// <param name="before">变换前消息。</param>
    /// <param name="after">变换后消息。</param>
    /// <returns>完全一致返回 true。</returns>
    public static bool SameRequestContents(IReadOnlyList<ApiMessage> before, IReadOnlyList<ApiMessage> after) {
        if (before.Count != after.Count) return false;
        for (var i = 0; i < before.Count; i++) {
            if (before[i].Role != after[i].Role
                || !string.Equals(before[i].Content, after[i].Content, StringComparison.Ordinal)) {
                return false;
            }
        }
        return true;
    }
}
