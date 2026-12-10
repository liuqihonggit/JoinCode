namespace Core.Hooks.ToolPermission;

/// <summary>
/// 权限决策基类 — 派生 Allow/Deny/Ask 三种决策
/// </summary>
public abstract record PermissionDecision {
    /// <summary>
    /// 决策行为类型
    /// </summary>
    public abstract PermissionBehavior Behavior { get; }
}
