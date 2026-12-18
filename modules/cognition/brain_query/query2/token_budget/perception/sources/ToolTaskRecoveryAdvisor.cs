namespace Core.Query.Perception;

/// <summary>恢复建议 — 看门狗只给决策，不自动执行；执行权仍归 AI/用户。</summary>
public enum ToolTaskRecoveryAction {
    /// <summary>证据不足，继续观察/检查。</summary>
    Inspect,
    /// <summary>只读类，可在取消后安全重试。</summary>
    Retry,
    /// <summary>副作用未知，建议取消并让 AI 重新选择。</summary>
    Cancel,
    /// <summary>通信/外部工具异常，建议换工具或重连。</summary>
    SwitchTool,
    /// <summary>写入/不可逆操作，升级给 AI/用户，禁止自动重试。</summary>
    Escalate,
}

/// <summary>幂等分类 — 决定卡住任务是否允许看门狗自动恢复（ADR 0225）。</summary>
public enum ToolTaskIdempotencyClass {
    /// <summary>只读工具 — 看门狗在升级态可自动取消并重启一次。</summary>
    ReadOnly,
    /// <summary>可重试但非只读（shell/mcp）— 取消或换工具后由 AI/用户重新发起，不自动执行。</summary>
    Retryable,
    /// <summary>写入/未知副作用 — 只升级给 AI/用户，禁止自动重试。</summary>
    NonRetryable,
}

/// <summary>恢复建议分类器 — 保守优先：写入默认不自动重试。</summary>
public static class ToolTaskRecoveryAdvisor {
    private static readonly string[] WriteMarkers = [
        "write", "edit", "delete", "patch", "apply", "commit", "push",
        "install", "remove", "move", "rename", "create",
    ];

    private static readonly string[] ReadMarkers = [
        "read", "list", "search", "get", "view", "query", "status", "check", "find",
    ];

    /// <summary>按健康态与工具语义给出保守恢复建议。</summary>
    public static ToolTaskRecoveryAction Recommend(ToolTaskSnapshot snapshot, ToolTaskHealthState state) {
        if (state is not ToolTaskHealthState.Escalated)
            return ToolTaskRecoveryAction.Inspect;

        // 组语义优先于名称启发：MCP 外部工具即便名字含 search，也可能涉及远端状态/通信。
        if (string.Equals(snapshot.GroupId, "mcp", StringComparison.OrdinalIgnoreCase))
            return ToolTaskRecoveryAction.SwitchTool;
        if (string.Equals(snapshot.GroupId, "shell", StringComparison.OrdinalIgnoreCase))
            return ToolTaskRecoveryAction.Cancel;

        var name = snapshot.ToolName.ToLowerInvariant();
        if (ContainsAny(name, WriteMarkers))
            return ToolTaskRecoveryAction.Escalate;
        if (ContainsAny(name, ReadMarkers))
            return ToolTaskRecoveryAction.Retry;

        return ToolTaskRecoveryAction.Escalate;
    }

    /// <summary>按工具语义给出幂等分类 —— 只有 <see cref="ToolTaskIdempotencyClass.ReadOnly"/> 允许看门狗自动重启。</summary>
    public static ToolTaskIdempotencyClass Classify(ToolTaskSnapshot snapshot) {
        if (string.Equals(snapshot.GroupId, "mcp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(snapshot.GroupId, "shell", StringComparison.OrdinalIgnoreCase))
            return ToolTaskIdempotencyClass.Retryable;

        var name = snapshot.ToolName.ToLowerInvariant();
        if (ContainsAny(name, WriteMarkers))
            return ToolTaskIdempotencyClass.NonRetryable;
        if (ContainsAny(name, ReadMarkers))
            return ToolTaskIdempotencyClass.ReadOnly;

        return ToolTaskIdempotencyClass.NonRetryable;
    }

    private static bool ContainsAny(string value, string[] markers) =>
        markers.Any(marker => value.Contains(marker, StringComparison.Ordinal));
}