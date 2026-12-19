namespace JoinCode.Abstractions.Security;

/// <summary>
/// 路径权限检查结果 — 对齐 TS checkReadPermissionForTool 返回的 PermissionDecision
/// </summary>
public sealed class PathPermissionCheckResult {
    /// <summary>
    /// 权限决策
    /// </summary>
    public PermissionBehavior Decision { get; }

    /// <summary>
    /// 决策原因
    /// </summary>
    public string? Reason { get; }

    /// <summary>
    /// 匹配的规则（如果有）
    /// </summary>
    public PathPermissionRule? MatchedRule { get; }

    /// <summary>命中的策略 id（例如 working-directory / read-deny-override）。</summary>
    public string? PolicyId { get; private set; }

    /// <summary>按顺序已执行过的策略 id 轨迹（含命中并停止的策略）。</summary>
    public IReadOnlyList<string> PolicyTrace { get; private set; } = [];

    /// <summary>附加策略轨迹 — 返回新结果，不改变原决策。</summary>
    public PathPermissionCheckResult WithPolicy(string policyId, IReadOnlyList<string> trace) =>
        new(Decision, Reason, MatchedRule) { PolicyId = policyId, PolicyTrace = trace };

    private PathPermissionCheckResult(PermissionBehavior decision, string? reason, PathPermissionRule? matchedRule) {
        Decision = decision;
        Reason = reason;
        MatchedRule = matchedRule;
    }

    /// <summary>
    /// 创建允许结果
    /// </summary>
    public static PathPermissionCheckResult Allow(string reason) =>
        new(PermissionBehavior.Allow, reason, null);

    /// <summary>
    /// 创建允许结果（携带匹配规则）
    /// </summary>
    public static PathPermissionCheckResult Allow(string reason, PathPermissionRule? rule) =>
        new(PermissionBehavior.Allow, reason, rule);

    /// <summary>
    /// 创建拒绝结果
    /// </summary>
    public static PathPermissionCheckResult Deny(string reason, PathPermissionRule? rule = null) =>
        new(PermissionBehavior.Deny, reason, rule);

    /// <summary>
    /// 创建需要确认结果
    /// </summary>
    public static PathPermissionCheckResult Ask(string reason, PathPermissionRule? rule = null) =>
        new(PermissionBehavior.Ask, reason, rule);

    /// <summary>
    /// 创建无效结果 — 路径不存在或乱码，硬错误直接报错给 AI，不询问不执行
    /// </summary>
    public static PathPermissionCheckResult Invalid(string reason) =>
        new(PermissionBehavior.Invalid, reason, null);
}