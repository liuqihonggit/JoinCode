namespace Core.Hooks.ToolPermission;

/// <summary>
/// 允许决策 — 表示权限请求被批准
/// </summary>
public sealed record PermissionAllowDecision : PermissionDecision {
    /// <summary>
    /// 决策行为 — 固定为 Allow
    /// </summary>
    public override PermissionBehavior Behavior => PermissionBehavior.Allow;

    /// <summary>
    /// 更新后的工具输入参数
    /// </summary>
    public required Dictionary<string, JsonElement> UpdatedInput { get; init; }

    /// <summary>
    /// 用户是否修改了输入
    /// </summary>
    public bool UserModified { get; init; }

    /// <summary>
    /// 决策原因
    /// </summary>
    public PermissionDecisionReason? DecisionReason { get; init; }

    /// <summary>
    /// 接受反馈文本
    /// </summary>
    public string? AcceptFeedback { get; init; }
}
