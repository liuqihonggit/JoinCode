namespace Core.Hooks.ToolPermission;

/// <summary>
/// 拒绝决策 — 表示权限请求被拒绝
/// </summary>
public sealed record PermissionDenyDecision : PermissionDecision {
    /// <summary>
    /// 决策行为 — 固定为 Deny
    /// </summary>
    public override PermissionBehavior Behavior => PermissionBehavior.Deny;

    /// <summary>
    /// 拒绝消息
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// 决策原因
    /// </summary>
    public required PermissionDecisionReason DecisionReason { get; init; }
}
