namespace JoinCode.Abstractions.Utils;

/// <summary>审核标准 — 代码审查（/review）或安全审查（/security-review）。</summary>
public enum ReviewStandard {
    /// <summary>代码审查（逻辑/契约/测试三维度）。</summary>
    Code,

    /// <summary>安全审查（权限/输入/凭据三维度）。</summary>
    Security,
}

/// <summary>鱼群规模档位 — 只影响每轮审核鱼群的节点数，不影响收敛规则与门禁。</summary>
public enum ReviewerMode {
    /// <summary>3 条金鱼（默认）：3 个只读 verification 节点并行审不同维度。</summary>
    ThreeFish,

    /// <summary>1 条金鱼（省成本）：1 个只读 goldfish 节点合并审全部维度。</summary>
    OneFish,
}

/// <summary>审核工作流阶段 — 主机阶段门禁的唯一状态源（状态机见 TASK382 §3.10）。</summary>
public enum ReviewWorkflowPhase {
    /// <summary>已启动，等待主代理提交首个审核鱼群。</summary>
    AwaitingReviewDispatch,

    /// <summary>审核鱼群已提交，等待异步回抛。</summary>
    AwaitingReviewResults,

    /// <summary>有金鱼节点失败/中断，等待 swarm_control(replace) 补同维度新金鱼。</summary>
    AwaitingReplace,

    /// <summary>审核鱼群全部节点完成，等待主代理汇总并写 round_gate。</summary>
    ReviewAggregate,

    /// <summary>审核有阻塞问题，等待按类修复并派新鱼群复审。</summary>
    AwaitingFix,

    /// <summary>代码已改或还需 clean 确认，必须派新审核鱼群。</summary>
    AwaitingReReviewDispatch,

    /// <summary>连续 2 个 clean round，工作流收敛。</summary>
    Converged,

    /// <summary>工作流已终止（熔断/降级/求助/放弃/阻塞上报）。</summary>
    Stopped,
}

/// <summary>最近一次审核运行的最终状态（按鱼群全部必需节点聚合）。</summary>
public enum ReviewerRunState {
    /// <summary>尚未运行/未完成（NotRun，fail-closed：不得计 clean）。</summary>
    NotRun,

    /// <summary>审核鱼群运行中/等待回抛。</summary>
    InProgress,

    /// <summary>本轮鱼群全部必需节点 completed。</summary>
    Completed,

    /// <summary>鱼群环境不可用时的显式降级：单条 agent(subagent_type=verification) 完成。</summary>
    SingleFallbackCompleted,
}

/// <summary>鱼群单节点快照状态（由主机从 swarm 记录映射，避免宿主层直接依赖 SwarmBeeState）。</summary>
public enum ReviewSwarmNodeStatus {
    /// <summary>等待依赖/排队。</summary>
    Pending,

    /// <summary>执行中。</summary>
    Running,

    /// <summary>完成。</summary>
    Completed,

    /// <summary>失败/打断/屏蔽/卡死。</summary>
    Failed,

    /// <summary>已被替换（保留记录，不参与当前判定）。</summary>
    Replaced,
}

/// <summary>审核鱼群节点候选 — 提交校验输入（id / variant / 依赖 / 写边界）。</summary>
/// <param name="Id">节点 id。</param>
/// <param name="Variant">节点有效变体（省略继承鱼群默认，可能为 null）。</param>
/// <param name="HasDependsOn">是否声明了 depends_on（审核鱼群必须并行）。</param>
/// <param name="HasNodeAllowedPaths">是否声明了节点级 allowed_paths（审核鱼群必须只读）。</param>
public sealed record ReviewSwarmNodeCandidate(string Id, string? Variant, bool HasDependsOn, bool HasNodeAllowedPaths);

/// <summary>审核鱼群节点运行快照 — 一次同步得到的单节点状态。</summary>
/// <param name="NodeId">节点 id（replace 后为新节点 id）。</param>
/// <param name="ReplacedFrom">替换来源节点 id（无则 null）。</param>
/// <param name="Attempt">尝试序号（replace 递增）。</param>
/// <param name="Status">节点状态。</param>
public sealed record ReviewSwarmNodeSnapshot(string NodeId, string? ReplacedFrom, int Attempt, ReviewSwarmNodeStatus Status);

/// <summary>鱼群单节点运行状态（供报告与账本记录）。</summary>
/// <param name="NodeId">节点 id。</param>
/// <param name="State">节点状态。</param>
public sealed record FishRunRecord(string NodeId, ReviewSwarmNodeStatus State);

/// <summary>提交审核鱼群后的校验/接受结果。</summary>
/// <param name="Accepted">是否被接受为本轮合规审核鱼群。</param>
/// <param name="Reason">拒绝原因（accepted=false 时非空）。</param>
/// <param name="SwarmId">鱼群 id（accepted=true 时非空）。</param>
public sealed record ReviewDispatchResult(bool Accepted, string? Reason, SwarmId? SwarmId);

/// <summary>3 自验 pass 的裁决结果。</summary>
/// <param name="Allowed">是否允许通过。</param>
/// <param name="Reason">拒绝原因（allowed=false 时非空）。</param>
public sealed record ReviewPassDecision(bool Allowed, string? Reason) {
    /// <summary>允许通过。</summary>
    public static ReviewPassDecision Allow { get; } = new(true, null);

    /// <summary>拒绝通过。</summary>
    /// <param name="reason">拒绝原因。</param>
    /// <returns>拒绝结果。</returns>
    public static ReviewPassDecision Reject(string reason) => new(false, reason);
}

/// <summary>
/// 审核工作流会话 — 会话级状态机（TASK382 / ADR 0261）。
/// <para>
/// 双档统一：<see cref="ReviewerMode.ThreeFish"/> = 3 节点审核鱼群，<see cref="ReviewerMode.OneFish"/> = 1 节点 `goldfish` 审核鱼群，
/// 都走同一套校验、异步回抛与门禁；只影响 <see cref="ReviewSchoolSpec.RequiredNodeIds"/> 的节点集合。
/// </para>
/// </summary>
public sealed class ReviewWorkflowSession {
    /// <summary>审核失败轮上限 — 达到强制 7 重新规划（ReviewWorkflowSession.MaxReviewRounds，默认 3）。</summary>
    public static readonly int MaxReviewRounds = FeatureFlagCatalog.GetInt("ReviewWorkflowSession.MaxReviewRounds"); // yaml默认 3

    /// <summary>churn 上限 — 达到强制 7 重新规划（ReviewWorkflowSession.MaxChurn，默认 1）。</summary>
    public static readonly int MaxChurn = FeatureFlagCatalog.GetInt("ReviewWorkflowSession.MaxChurn"); // yaml默认 1

    /// <summary>收敛所需连续 clean round 数（ReviewWorkflowSession.CleanRoundsToConverge，默认 2）。</summary>
    public static readonly int CleanRoundsToConverge = FeatureFlagCatalog.GetInt("ReviewWorkflowSession.CleanRoundsToConverge"); // yaml默认 2

    private readonly Dictionary<string, ReviewSwarmNodeStatus> _fishRuns = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<SwarmId> _usedSwarmIds = new();
    private readonly Dictionary<string, int> _defectClassReworks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _lastReworkedClasses = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 创建审核工作流会话。
    /// </summary>
    /// <param name="standard">审核标准。</param>
    /// <param name="mode">鱼群规模档位。</param>
    public ReviewWorkflowSession(ReviewStandard standard, ReviewerMode mode) {
        Standard = standard;
        Mode = mode;
        Phase = ReviewWorkflowPhase.AwaitingReviewDispatch;
    }

    /// <summary>审核标准。</summary>
    public ReviewStandard Standard { get; }

    /// <summary>鱼群规模档位（一轮内固定）。</summary>
    public ReviewerMode Mode { get; }

    /// <summary>跨轮审核发现账本（随工作流跨查询持久化）。</summary>
    public ReviewFindingLedger Ledger { get; } = new();

    /// <summary>审核入账序号（跨查询累计，避免回调新起查询后轮次归零）。</summary>
    public int ReviewAttempts { get; private set; }

    /// <summary>上一次按类返工的 subject（用于下一轮 churn 判定，跨查询保留）。</summary>
    public string? LastReworkSubject { get; private set; }

    /// <summary>上一次按类返工覆盖的类集合（churn 判定：下一轮冒出集合外的新类）。</summary>
    public IReadOnlySet<string> LastReworkedClasses => _lastReworkedClasses;

    /// <summary>各类累计返工次数（跨查询累计，超过 MaxDefectReworks 熔断）。</summary>
    public IReadOnlyDictionary<string, int> DefectClassReworks => _defectClassReworks;

    /// <summary>当前阶段。</summary>
    public ReviewWorkflowPhase Phase { get; private set; }

    /// <summary>待回抛的审核鱼群 id（非 null 时允许结束本轮等待异步回抛）。</summary>
    public SwarmId? PendingSwarmId { get; private set; }

    /// <summary>最近一次提交的鱼群 id。</summary>
    public SwarmId? LastSwarmId { get; private set; }

    /// <summary>已提交的审核鱼群次数。</summary>
    public int DispatchCount { get; private set; }

    /// <summary>已计入的失败审核轮数（本轮引入 blocker/major 的 3 fail）。</summary>
    public int ReviewRounds { get; private set; }

    /// <summary>连续 clean round 数。</summary>
    public int CleanRounds { get; private set; }

    /// <summary>churn 次数。</summary>
    public int ChurnCount { get; private set; }

    /// <summary>代码已变更或还需确认 clean：必须派新审核鱼群才能再次 pass。</summary>
    public bool NeedsReReview { get; private set; }

    /// <summary>最近一次审核运行状态。</summary>
    public ReviewerRunState LastReviewerRun { get; private set; } = ReviewerRunState.NotRun;

    /// <summary>最近一次被拒原因（提交不合规 / 3 自验 pass 被拒等）。</summary>
    public string? LastRejectReason { get; private set; }

    /// <summary>最近状态说明（写日志/报告用）。</summary>
    public string? LastStatusNote { get; private set; }

    /// <summary>当前鱼群各必需节点的运行状态。</summary>
    public IReadOnlyList<FishRunRecord> CurrentFishRuns {
        get {
            var list = new List<FishRunRecord>();
            foreach (var required in ReviewSchoolSpec.RequiredNodeIds(Standard, Mode)) {
                var state = _fishRuns.TryGetValue(required, out var value) ? value : ReviewSwarmNodeStatus.Pending;
                list.Add(new FishRunRecord(required, state));
            }
            return list;
        }
    }

    /// <summary>是否已终止（终态 Stopped，门禁不再阻断）。</summary>
    public bool IsStopped => Phase == ReviewWorkflowPhase.Stopped;

    /// <summary>是否已收敛（连续 2 个 clean round）。</summary>
    public bool IsConverged => Phase == ReviewWorkflowPhase.Converged;

    /// <summary>工作流是否仍受门禁约束（未 Stopped）。</summary>
    public bool IsActive => Phase != ReviewWorkflowPhase.Stopped;

    /// <summary>档位显示名（3 条金鱼 / 1 条金鱼）。</summary>
    public string ModeDisplay => ReviewSchoolSpec.DisplayMode(Mode);

    /// <summary>档位日志 token（3fish / 1fish）。</summary>
    public string ModeToken => ReviewSchoolSpec.ModeToken(Mode);

    /// <summary>
    /// 校验并接受一次审核鱼群提交（仅接受当前档位要求的节点集合）。
    /// </summary>
    /// <param name="swarmId">提交返回的鱼群 id。</param>
    /// <param name="nodes">提交的节点候选列表。</param>
    /// <param name="hasBoundaryWritePaths">鱼群级 boundaries 是否声明了 allowed_paths（有则非只读）。</param>
    /// <returns>校验结果。</returns>
    public ReviewDispatchResult ValidateAndAcceptDispatch(
        SwarmId swarmId,
        IReadOnlyList<ReviewSwarmNodeCandidate> nodes,
        bool hasBoundaryWritePaths) {
        if (swarmId.IsEmpty)
            return Reject("提交结果缺少 swarm_id，无法确认审核鱼群已受理");

        if (IsStopped)
            return Reject("审核工作流已终止，不能继续派新审核鱼群；需要再审请重新 /review");
        if (IsConverged)
            return Reject("审核工作流已收敛，不能继续派新审核鱼群；需要再审请重新 /review");
        if (Phase == ReviewWorkflowPhase.ReviewAggregate)
            return Reject("上一轮审核鱼群已回抛但尚未汇总入账：先 round_gate(choice=3, verdict=..., defect_class=..., sources=...) 完成本轮记录，再派新鱼群");
        if (Phase == ReviewWorkflowPhase.AwaitingFix)
            return Reject("审核有阻塞问题尚未修复：先按类修改文件（写工具成功）再派新审核鱼群复审，禁止对未改动代码空转复审");

        if (!ReviewSchoolSpec.ValidateSubmission(Standard, Mode, nodes, hasBoundaryWritePaths, out var reason))
            return Reject(reason ?? $"提交的节点集合不符合当前档位 {ModeDisplay} 要求");

        if (PendingSwarmId is not null)
            return Reject($"已有审核鱼群 {PendingSwarmId.Value} 在运行/等待回抛，不得重复提交；等回抛并完成本轮汇总后再派新鱼群");

        if (_usedSwarmIds.Contains(swarmId))
            return Reject($"鱼群 {swarmId.Value} 已用于之前的审核轮，复审必须使用新 swarm_id + 新金鱼（不复用上一轮）");

        _usedSwarmIds.Add(swarmId);
        PendingSwarmId = swarmId;
        LastSwarmId = swarmId;
        DispatchCount++;
        NeedsReReview = false;
        LastReviewerRun = ReviewerRunState.InProgress;
        Phase = ReviewWorkflowPhase.AwaitingReviewResults;
        LastRejectReason = null;
        _fishRuns.Clear();
        foreach (var required in ReviewSchoolSpec.RequiredNodeIds(Standard, Mode))
            _fishRuns[required] = ReviewSwarmNodeStatus.Pending;
        LastStatusNote = $"已提交审核鱼群 {swarmId.Value}（{ModeDisplay}，第 {DispatchCount} 次派审）";
        return new ReviewDispatchResult(true, null, swarmId);
    }

    /// <summary>记录一次被拒绝的提交（不合规或 shadow 未真跑）。</summary>
    /// <param name="reason">拒绝原因。</param>
    /// <returns>拒绝结果。</returns>
    public ReviewDispatchResult Reject(string reason) {
        LastRejectReason = reason;
        return new ReviewDispatchResult(false, reason, null);
    }

    /// <summary>
    /// 用鱼群节点快照同步本轮审核状态（处理 replace 后节点 id 变化；按必需节点聚合）。
    /// </summary>
    /// <param name="swarmId">回抛/查询的鱼群 id（必须匹配 <see cref="PendingSwarmId"/>）。</param>
    /// <param name="nodes">鱼群全部节点快照。</param>
    /// <returns>状态发生变化返回 true。</returns>
    public bool ObserveSwarmNodes(SwarmId swarmId, IReadOnlyList<ReviewSwarmNodeSnapshot> nodes) {
        if (!EqualityComparer<SwarmId?>.Default.Equals(swarmId, PendingSwarmId) || nodes.Count == 0)
            return false;

        var requiredIds = ReviewSchoolSpec.RequiredNodeIds(Standard, Mode);
        var effective = new Dictionary<string, ReviewSwarmNodeSnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes.OrderBy(n => n.Attempt)) {
            if (node.Status == ReviewSwarmNodeStatus.Replaced)
                continue;
            var required = ResolveRequiredNodeId(node, requiredIds);
            if (required is null)
                continue;
            if (!effective.TryGetValue(required, out var current) || node.Attempt >= current.Attempt)
                effective[required] = node;
        }

        var changed = false;
        foreach (var required in requiredIds) {
            var status = effective.TryGetValue(required, out var node) ? node.Status : ReviewSwarmNodeStatus.Pending;
            if (!_fishRuns.TryGetValue(required, out var previous) || previous != status) {
                _fishRuns[required] = status;
                changed = true;
            }
        }

        var allCompleted = requiredIds.All(id => _fishRuns.TryGetValue(id, out var s) && s == ReviewSwarmNodeStatus.Completed);
        if (allCompleted && PendingSwarmId is not null) {
            PendingSwarmId = null;
            LastReviewerRun = ReviewerRunState.Completed;
            Phase = ReviewWorkflowPhase.ReviewAggregate;
            LastStatusNote = $"审核鱼群 {swarmId.Value} 全部节点 completed（{ModeDisplay}）";
            return true;
        }

        var allTerminal = requiredIds.All(id => _fishRuns.TryGetValue(id, out var s)
            && s is ReviewSwarmNodeStatus.Completed or ReviewSwarmNodeStatus.Failed);
        if (allTerminal && PendingSwarmId is not null) {
            LastReviewerRun = ReviewerRunState.NotRun;
            if (Phase != ReviewWorkflowPhase.AwaitingReplace) {
                Phase = ReviewWorkflowPhase.AwaitingReplace;
                var failed = requiredIds.Where(id => _fishRuns[id] == ReviewSwarmNodeStatus.Failed).ToList();
                LastStatusNote = $"审核鱼群 {swarmId.Value} 有金鱼失败/未完成：{string.Join("/", failed)}；用 swarm_control(action=replace) 补同维度新金鱼，补齐 completed 前不得计 clean";
                return true;
            }
            return false;
        }

        if (changed) {
            var parts = requiredIds.Select(id => $"{id}={_fishRuns[id].ToString().ToLowerInvariant()}");
            LastStatusNote = $"审核鱼群 {swarmId.Value} 运行中：{string.Join("，", parts)}";
        }
        return changed;
    }

    /// <summary>
    /// 环境不可用（SwarmFormation 关或 shadow）时的显式单条降级完成。
    /// </summary>
    /// <returns>是否接受该降级完成。</returns>
    public bool ObserveSingleFallback() {
        if (IsStopped || IsConverged || PendingSwarmId is not null || Phase is ReviewWorkflowPhase.ReviewAggregate or ReviewWorkflowPhase.AwaitingFix)
            return false;

        _fishRuns.Clear();
        LastReviewerRun = ReviewerRunState.SingleFallbackCompleted;
        NeedsReReview = false;
        Phase = ReviewWorkflowPhase.ReviewAggregate;
        LastStatusNote = $"环境降级：单条 agent(verification) 金鱼完成审核（{ModeDisplay}，reviewer=single-fallback）";
        return true;
    }

    /// <summary>
    /// 观测到写工具成功 — 标记需要复审；若处于可复审阶段则立即转入 AwaitingReReviewDispatch。
    /// </summary>
    /// <returns>状态发生变化返回 true。</returns>
    public bool ObserveWrite() {
        if (IsStopped)
            return false;

        var changed = !NeedsReReview;
        NeedsReReview = true;
        if (Phase != ReviewWorkflowPhase.AwaitingReviewResults && Phase != ReviewWorkflowPhase.AwaitingReplace
            && Phase != ReviewWorkflowPhase.AwaitingReReviewDispatch) {
            Phase = ReviewWorkflowPhase.AwaitingReReviewDispatch;
            changed = true;
        }
        if (changed) {
            LastReviewerRun = LastReviewerRun == ReviewerRunState.InProgress ? ReviewerRunState.InProgress : ReviewerRunState.NotRun;
            LastStatusNote = "检测到写文件：代码已变化，必须派新审核鱼群复审（不复用上一轮金鱼）";
        }
        return changed;
    }

    /// <summary>记录一次失败审核轮（由 RoundGateSession 的 3 自验 fail 触发）。</summary>
    public void NotifyReviewFail() {
        if (IsStopped)
            return;

        ReviewRounds++;
        NeedsReReview = true;
        if (Phase is ReviewWorkflowPhase.ReviewAggregate or ReviewWorkflowPhase.Converged or ReviewWorkflowPhase.AwaitingReReviewDispatch or ReviewWorkflowPhase.AwaitingReviewResults)
            Phase = ReviewWorkflowPhase.AwaitingFix;
        LastStatusNote = $"审核失败轮 +1（{ReviewRounds}/{MaxReviewRounds}）：按类修复后必须派新审核鱼群复审";
    }

    /// <summary>记录一次 churn（同一返工项下一轮又出现新类）。</summary>
    public void NotifyChurn() {
        if (IsStopped)
            return;

        ChurnCount++;
        LastStatusNote = $"churn +1（{ChurnCount}/{MaxChurn}）：同一 subject 返工后下一轮又出现新类，转 7 重新规划";
    }

    /// <summary>记录一次按类返工（由 RoundGateSession 的 8 返工触发）。</summary>
    public void NotifyRework() {
        if (IsStopped)
            return;

        Phase = ReviewWorkflowPhase.AwaitingFix;
        LastStatusNote = "已按类返工：修完后必须派新审核鱼群复审";
    }

    /// <summary>
    /// 裁决 3 自验 verdict=pass 是否允许。
    /// </summary>
    /// <returns>裁决结果。</returns>
    public ReviewPassDecision EvaluateSelfAcceptPass() {
        if (IsStopped)
            return ReviewPassDecision.Allow;

        if (LastReviewerRun is not (ReviewerRunState.Completed or ReviewerRunState.SingleFallbackCompleted))
            return ReviewPassDecision.Reject($"3 自验 pass 被拒：审核鱼群尚未完成（当前阶段：{Phase}，最近审核运行：{LastReviewerRun}）。先按 review_workflow 提交/等待审核鱼群。");

        if (NeedsReReview) {
            if (Phase == ReviewWorkflowPhase.ReviewAggregate)
                Phase = ReviewWorkflowPhase.AwaitingReReviewDispatch;
            return ReviewPassDecision.Reject("3 自验 pass 被拒：代码已修改或还需确认 clean，必须派新审核鱼群复审（新 swarm_id + 新金鱼，不复用上一轮）。");
        }

        if (Phase == ReviewWorkflowPhase.Converged)
            return ReviewPassDecision.Allow;

        CleanRounds++;
        if (CleanRounds >= CleanRoundsToConverge) {
            Phase = ReviewWorkflowPhase.Converged;
            LastStatusNote = $"已收敛：连续 {CleanRounds} 个 clean round（{ModeDisplay}）";
        } else {
            Phase = ReviewWorkflowPhase.AwaitingReReviewDispatch;
            NeedsReReview = true;
            LastStatusNote = $"clean round {CleanRounds}/{CleanRoundsToConverge}：还需按同一规模派新审核鱼群确认";
        }
        return ReviewPassDecision.Allow;
    }

    /// <summary>
    /// 收尾拦截判定 — 返回是否应拦截；true 时 <paramref name="reason"/> 给出当前档位与下一步。
    /// </summary>
    /// <param name="reason">拦截原因（未拦截时为空串）。</param>
    /// <returns>true 表示必须拦截收尾。</returns>
    public bool TryGetStopBlock(out string reason) {
        reason = string.Empty;
        if (IsStopped || IsConverged || (Phase == ReviewWorkflowPhase.AwaitingReviewResults && PendingSwarmId is not null))
            return false;

        var required = string.Join("/", ReviewSchoolSpec.RequiredNodeIds(Standard, Mode));
        reason = Phase switch {
            ReviewWorkflowPhase.AwaitingReviewDispatch =>
                $"审核工作流已启动但还没派审核鱼群（档位：{ModeDisplay}）。必须调用 swarm_spawn 提交 1 个审核鱼群（{ModeToken}：{required}，全部 variant=verification 只读并行），提交后结束本轮等回抛。",
            ReviewWorkflowPhase.AwaitingReReviewDispatch =>
                $"必须派新审核鱼群复审（档位：{ModeDisplay}；新 swarm_id + 新金鱼，不复用上一轮；{ModeToken}：{required}），只给新增 diff + 未关闭类 + 上轮已修类。",
            ReviewWorkflowPhase.AwaitingReviewResults =>
                $"审核鱼群运行中，等待回抛（档位：{ModeDisplay}）；不得自行收尾。",
            ReviewWorkflowPhase.AwaitingReplace =>
                $"审核鱼群有金鱼失败/未完成（档位：{ModeDisplay}）：用 swarm_control(action=replace) 补同维度新金鱼，补齐 completed 前不得汇总或计 clean；上一次状态：{LastStatusNote ?? "-"}",
            ReviewWorkflowPhase.ReviewAggregate =>
                $"审核鱼群已回抛（档位：{ModeDisplay}）：先汇总入账并调用 round_gate(choice=3, verdict=..., defect_class=...)；有 blocker/major 选 8 返工，无则 verdict=pass。",
            ReviewWorkflowPhase.AwaitingFix =>
                $"审核有 blocker/major：按类修复后必须派新审核鱼群复审（档位：{ModeDisplay}；新 swarm_id + 新金鱼）再 3 自验 pass。",
            _ => string.Empty,
        };
        return reason.Length > 0;
    }

    /// <summary>终止工作流（熔断/重新规划/降级/求助/放弃/阻塞上报/用户取消）。</summary>
    public void Stop() {
        PendingSwarmId = null;
        Phase = ReviewWorkflowPhase.Stopped;
        LastStatusNote = "审核工作流已终止（Stopped）";
    }

    /// <summary>分配下一个审核入账序号（跨查询累计）。</summary>
    /// <returns>新的审核序号。</returns>
    public int NextReviewAttempt() => ++ReviewAttempts;

    /// <summary>记录一次按类返工（跨查询保留 churn 判定上下文与类返工次数）。</summary>
    /// <param name="subject">返工项 subject（可为空，空时取首个类）。</param>
    /// <param name="classes">本次返工覆盖的类集合。</param>
    public void RecordRework(string? subject, IReadOnlyList<string> classes) {
        LastReworkSubject = string.IsNullOrWhiteSpace(subject) ? classes[0] : subject;
        _lastReworkedClasses.Clear();
        foreach (var className in classes)
            _lastReworkedClasses.Add(className);
        foreach (var className in classes)
            _defectClassReworks[className] = (_defectClassReworks.TryGetValue(className, out var count) ? count : 0) + 1;
    }

    /// <summary>取当前最大类返工次数（用于超限熔断判定）。</summary>
    /// <returns>单个类累计返工次数的最大值。</returns>
    public int MaxClassReworkCount() {
        var max = 0;
        foreach (var count in _defectClassReworks.Values)
            max = Math.Max(max, count);
        return max;
    }

    /// <summary>消费上一次返工标记（下一轮 fail 判定 churn 后清除，避免跨多轮重复命中）。</summary>
    public void ClearReworkMark() {
        LastReworkSubject = null;
        _lastReworkedClasses.Clear();
    }

    /// <summary>生成单行工作流状态（日志与提示词用）。</summary>
    /// <returns>状态文本。</returns>
    public string BuildStatusLine() =>
        $"档位={ModeDisplay}｜阶段={Phase}｜失败轮={ReviewRounds}/{MaxReviewRounds}｜连续clean={CleanRounds}/{CleanRoundsToConverge}" +
        $"｜churn={ChurnCount}/{MaxChurn}｜待复审={(NeedsReReview ? "是" : "否")}｜最近审核={LastReviewerRun}" +
        $"｜待回抛鱼群={(PendingSwarmId?.Value ?? "无")}";

    private static string? ResolveRequiredNodeId(ReviewSwarmNodeSnapshot node, IReadOnlyList<string> requiredIds) {
        foreach (var required in requiredIds) {
            if (MatchesRequired(node.NodeId, required) || (!string.IsNullOrWhiteSpace(node.ReplacedFrom) && MatchesRequired(node.ReplacedFrom, required)))
                return required;
        }
        return null;
    }

    private static bool MatchesRequired(string candidate, string required) =>
        string.Equals(candidate, required, StringComparison.OrdinalIgnoreCase)
        || candidate.StartsWith(required + "-", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 会话级审核工作流注册表 — 让 /review 命令、关键词注入与 QueryEngine 共享同一会话的审核状态。
/// 键为 SessionId 字符串（空会话归一化为默认会话 id）。
/// </summary>
public static class ReviewWorkflowRegistry {
    private static readonly ConcurrentDictionary<string, ReviewWorkflowSession> Sessions = new(StringComparer.Ordinal);

    /// <summary>工作流功能是否启用（总开关与子开关同时开启）。</summary>
    public static bool IsWorkflowEnabled => JccFeatureFlags.ReviewConvergenceEnabled && JccFeatureFlags.ReviewConvergenceWorkflowEnabled;

    /// <summary>归一化会话键。</summary>
    /// <param name="sessionId">会话标识（可空）。</param>
    /// <returns>非空会话键。</returns>
    public static string NormalizeKey(SessionId? sessionId) =>
        sessionId is { IsEmpty: false } sid ? sid.Value : "default";

    /// <summary>读取会话当前的审核工作流（无则 null）。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <returns>审核工作流或 null。</returns>
    public static ReviewWorkflowSession? Get(SessionId? sessionId) {
        if (!JccFeatureFlags.ReviewConvergenceEnabled || !JccFeatureFlags.ReviewConvergenceWorkflowEnabled)
            return null;
        if (!Sessions.TryGetValue(NormalizeKey(sessionId), out var session))
            return null;
        if (session.IsStopped || session.IsConverged) {
            Sessions.TryRemove(NormalizeKey(sessionId), out _);
            return null;
        }
        return session;
    }

    /// <summary>启动（覆盖）会话的审核工作流。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="standard">审核标准。</param>
    /// <param name="mode">鱼群规模档位。</param>
    /// <returns>新建的工作流会话。</returns>
    public static ReviewWorkflowSession Start(SessionId? sessionId, ReviewStandard standard, ReviewerMode mode) {
        var session = new ReviewWorkflowSession(standard, mode);
        Sessions[NormalizeKey(sessionId)] = session;
        return session;
    }

    /// <summary>清除会话的审核工作流（用户取消/结束）。</summary>
    /// <param name="sessionId">会话标识。</param>
    public static void Clear(SessionId? sessionId) => Sessions.TryRemove(NormalizeKey(sessionId), out _);

    /// <summary>清除全部审核工作流（测试用）。</summary>
    public static void ClearAll() => Sessions.Clear();
}