namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// 删除闸门策略链 — 按显式顺序执行 <see cref="IDeletionGatePolicy"/> 零件，首个非 null 决策短路（ADR 0228）。
/// <para>
/// 纵深防御约定：① 必需策略零件缺失（YAML 误禁用/漏注册）→ fail-closed 阻断，而不是静默放行；
/// ② 单个策略抛异常 → fail-closed 阻断并写诊断；③ 链走完仍无决策 → fail-closed 阻断。
/// </para>
/// </summary>
public sealed class DeletionGateChain {
    private static readonly string[] RequiredPolicyNames = [
        "reparse-point-target",
        "reparse-point-subtree",
        "protected-path",
        "incomplete-scan",
        "unverifiable-scan",
        "hard-size",
        "hard-file-count",
        "caution-size",
        "non-empty",
        "truncation-or-ancestor",
    ];

    private static readonly Lazy<DeletionGateChain> LazyDefault =
        new(static () => new DeletionGateChain(CreateDefaultPolicies()), LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly IReadOnlyList<IDeletionGatePolicy> _policies;

    /// <summary>默认链（内置全部默认策略，供静态兼容入口与测试使用）。</summary>
    public static DeletionGateChain Default => LazyDefault.Value;

    /// <summary>按顺序排列的策略零件。</summary>
    public IReadOnlyList<IDeletionGatePolicy> Policies => _policies;

    /// <summary>缺失的必需策略名称（非空表示链不完整，评估时 fail-closed 阻断）。</summary>
    public IReadOnlyList<string> MissingRequiredPolicies { get; }

    /// <summary>链是否完整（必需策略齐全）。</summary>
    public bool IsComplete => MissingRequiredPolicies.Count == 0;

    /// <summary>链结构诊断摘要（策略名+顺序）。</summary>
    public string DiagnosticSummary =>
        $"policies={_policies.Count} [{string.Join(" > ", _policies.Select(static p => $"{p.Order}:{p.Name}"))}]"
        + (IsComplete ? string.Empty : $" missing=[{string.Join(",", MissingRequiredPolicies)}]");

    /// <summary>构造策略链。</summary>
    /// <param name="policies">
    /// 注入的策略零件；null 时使用内置默认链（静态兼容入口/测试）；
    /// 传入空集合表示装配结果为零零件，会因缺失必需策略而 fail-closed。
    /// </param>
    public DeletionGateChain(IEnumerable<IDeletionGatePolicy>? policies = null) {
        _policies = policies is null ? OrderPolicies(CreateDefaultPolicies()) : OrderPolicies(policies);
        MissingRequiredPolicies = RequiredPolicyNames
            .Where(name => !_policies.Any(policy => string.Equals(policy.Name, name, StringComparison.Ordinal)))
            .ToArray();
        if (!IsComplete) {
            Diag.WriteLine($"[DELETION-GUARD] chain incomplete (fail-closed): {DiagnosticSummary}");
        }
    }

    /// <summary>评估删除闸门。</summary>
    /// <param name="context">评估上下文。</param>
    /// <returns>首个决策；缺失策略/策略异常/无决策均返回 Block（fail-closed）。</returns>
    public DeletionGateDecision Evaluate(DeletionGateContext context) {
        ArgumentNullException.ThrowIfNull(context);
        if (MissingRequiredPolicies.Count > 0) {
            return new DeletionGateDecision(DeletionGateVerdict.Block,
                $"删除闸门策略缺失（fail-closed）：{string.Join("、", MissingRequiredPolicies)}，拒绝删除");
        }
        foreach (var policy in _policies) {
            try {
                if (policy.TryEvaluate(context, out var decision)) return decision;
            } catch (Exception ex) {
                Diag.WriteLine($"[DELETION-GUARD] policy={policy.Name} threw {ex.GetType().Name}: {ex.Message}");
                return new DeletionGateDecision(DeletionGateVerdict.Block,
                    $"删除闸门策略 {policy.Name} 执行异常（fail-closed）：{ex.Message}");
            }
        }
        Diag.WriteLine($"[DELETION-GUARD] chain exhausted without decision (fail-closed): {DiagnosticSummary}");
        return new DeletionGateDecision(DeletionGateVerdict.Block, "删除闸门链未给出判定（fail-closed），拒绝删除");
    }

    private static IReadOnlyList<IDeletionGatePolicy> OrderPolicies(IEnumerable<IDeletionGatePolicy> policies) =>
        policies
            .OrderBy(static policy => policy.Order)
            .ThenBy(static policy => policy.Name, StringComparer.Ordinal)
            .ToArray();

    private static IDeletionGatePolicy[] CreateDefaultPolicies() => [
        new DeletionReparsePointTargetPolicy(),
        new DeletionReparsePointSubtreePolicy(),
        new DeletionProtectedPathPolicy(),
        new DeletionIncompleteScanPolicy(),
        new DeletionUnverifiableScanPolicy(),
        new DeletionBuildArtifactAllowPolicy(),
        new DeletionHardSizePolicy(),
        new DeletionHardFileCountPolicy(),
        new DeletionCautionSizePolicy(),
        new DeletionNonEmptyPolicy(),
        new DeletionTruncationOrAncestorPolicy(),
        new DeletionEmptyTargetAllowPolicy(),
    ];
}