namespace Core.Hooks.ToolPermission;

/// <summary>
/// 询问决策 — 表示权限请求需要用户确认
/// </summary>
public sealed record PermissionAskDecision : PermissionDecision {
    /// <summary>
    /// 决策行为 — 固定为 Ask
    /// </summary>
    public override PermissionBehavior Behavior => PermissionBehavior.Ask;

    /// <summary>
    /// 询问消息
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// 建议的权限更新列表
    /// </summary>
    public List<PermissionUpdate>? Suggestions { get; init; }

    /// <summary>
    /// 被阻止的路径
    /// </summary>
    public string? BlockedPath { get; init; }

    /// <summary>
    /// 待处理的分类器检查
    /// </summary>
    public object? PendingClassifierCheck { get; init; }

    /// <summary>
    /// 更新后的工具输入参数
    /// </summary>
    public Dictionary<string, JsonElement>? UpdatedInput { get; init; }
}
