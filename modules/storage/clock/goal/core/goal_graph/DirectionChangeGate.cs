namespace Core.Goal;

/// <summary>
/// L2 换向门 — 动态改 DAG 前必须产出根因 artifact，并按任务累计次数封顶（DSG055 §2.4）。
/// <para>
/// 三条硬规则：① 只允许在节点边界发起（本类实例随节点执行创建）；② 无根因不放行；
/// ③ 次数上限来自 <c>resources/dtot/policy.yml</c>，超限即置 <see cref="GraphExecutionContext.CoordinatorTerminated"/>
/// 并抛错终止循环，交给上层转用户确认。
/// </para>
/// </summary>
internal sealed class DirectionChangeGate {
    private readonly GraphExecutionContext _context;
    private readonly DToTPolicy _policy;
    private readonly string _nodeId;
    private readonly ILogger? _logger;
    private bool _authorized;

    /// <summary>初始化换向门。</summary>
    /// <param name="context">图执行上下文。</param>
    /// <param name="policy">换向门策略。</param>
    /// <param name="nodeId">发起换向的节点 id。</param>
    /// <param name="logger">可选日志记录器。</param>
    public DirectionChangeGate(GraphExecutionContext context, DToTPolicy policy, string nodeId, ILogger? logger) {
        _context = context;
        _policy = policy;
        _nodeId = nodeId;
        _logger = logger;
    }

    /// <summary>本节点执行内是否已声明根因 artifact。</summary>
    public bool IsAuthorized => _authorized;

    /// <summary>
    /// 声明本次换向的根因 artifact；缺根因/缺证据/无受阻证据/次数超限即拒绝。
    /// </summary>
    /// <param name="obstacle">受阻事实（同一 obstacle 需重复出现或本节点已失败重试，才算「确定奇异点」）。</param>
    /// <param name="rootCause">根因。</param>
    /// <param name="whyNewDirectionAvoidsIt">新方向为何能绕开根因。</param>
    /// <param name="evidenceRefs">受阻证据引用（文件:行 / 失败节点 / 重试记录）。</param>
    /// <exception cref="InvalidOperationException">缺根因/缺证据/无受阻证据/次数超限。</exception>
    public void Begin(string obstacle, string rootCause, string whyNewDirectionAvoidsIt, IReadOnlyList<string> evidenceRefs) {
        if (_authorized) {
            return;
        }

        if (_policy.RequireRootCause && string.IsNullOrWhiteSpace(rootCause)) {
            throw new InvalidOperationException(
                "[DTOT-DIRECTION-CHANGE] 换向被拒绝：缺少根因（rootCause 为空）。" +
                "处置：先用证据解析当前方向为何受阻，再声明新方向；禁止遇到阻力直接换搜索空间。");
        }

        if (string.IsNullOrWhiteSpace(obstacle)) {
            throw new InvalidOperationException(
                "[DTOT-DIRECTION-CHANGE] 换向被拒绝：缺少受阻事实（obstacle 为空）。" +
                "处置：写明具体卡在哪一步、哪个断言/测试/文件。");
        }

        if (string.IsNullOrWhiteSpace(whyNewDirectionAvoidsIt)) {
            throw new InvalidOperationException(
                "[DTOT-DIRECTION-CHANGE] 换向被拒绝：未说明新方向为何能绕开根因（whyNewDirectionAvoidsIt 为空）。");
        }

        if (evidenceRefs is null || evidenceRefs.Count == 0 || evidenceRefs.All(string.IsNullOrWhiteSpace)) {
            throw new InvalidOperationException(
                "[DTOT-DIRECTION-CHANGE] 换向被拒绝：缺少受阻证据引用（evidenceRefs 为空）。" +
                "处置：至少给出一条可核验证据（失败节点 id、重试次数、出错文件:行）。");
        }

        // 确定性受阻门槛：换向只允许发生在「确定奇异点」——同一 obstacle 已出现过一次，
        // 或本节点已失败重试，或图中已有失败节点。仅凭一句 AI 自由文本根因不得换向。
        var repeatedObstacle = _context.DirectionChanges.Any(change => string.Equals(change.Obstacle, obstacle, StringComparison.Ordinal));
        var nodeRetried = _context.GetRetryCount(_nodeId) > 0;
        var anyNodeFailed = _context.FailedCount > 0;
        if (!repeatedObstacle && !nodeRetried && !anyNodeFailed) {
            throw new InvalidOperationException(
                "[DTOT-DIRECTION-CHANGE] 换向被拒绝：缺少确定性受阻证据（obstacle 未重复、本节点未失败重试、图中无失败节点）。" +
                "处置：先在原方向完成一次可判定尝试并保留失败证据，再考虑换向。");
        }

        if (_context.DirectionChanges.Count >= _policy.MaxDirectionChanges) {
            _context.DirectionChangeLimitExceeded = true;
            _context.CoordinatorTerminated = true;
            _logger?.LogWarning("[DTOT-DIRECTION-CHANGE] 换向次数超限 {Used}/{Max}，终止循环转用户确认", _context.DirectionChanges.Count, _policy.MaxDirectionChanges);
            throw new InvalidOperationException(
                $"[DTOT-DIRECTION-CHANGE] 换向次数超限（{_context.DirectionChanges.Count}/{_policy.MaxDirectionChanges}）：" +
                "已终止本轮循环，请在下一轮向用户说明受阻根因并请求确认新方向。");
        }

        var change = new DirectionChange(_nodeId, obstacle, rootCause, whyNewDirectionAvoidsIt, _context.DirectionChanges.Count + 1, [.. evidenceRefs]);
        _context.DirectionChanges.Add(change);
        _authorized = true;
        Diag.WriteLine($"[DTOT-DIRECTION-CHANGE] 第 {change.ChangeIndex}/{_policy.MaxDirectionChanges} 次：node={_nodeId}, obstacle={obstacle}, rootCause={rootCause}, evidence={string.Join(";", evidenceRefs)}");
    }

    /// <summary>
    /// 校验动态改图是否已获授权。
    /// </summary>
    /// <param name="action">被拒绝的动作描述（用于报错）。</param>
    /// <exception cref="InvalidOperationException">未声明根因 artifact。</exception>
    public void EnsureAuthorized(string action) {
        if (_authorized) {
            return;
        }

        throw new InvalidOperationException(
            $"[DTOT-DIRECTION-CHANGE] 动态{action}被拒绝：换向必须先调用 BeginDirectionChange 产出根因 artifact。" +
            "处置：在节点输出中给出 Obstacle/RootCause/WhyNewDirection，再改图。");
    }
}
