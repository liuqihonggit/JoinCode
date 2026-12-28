namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 轮次闸门状态机 — 每轮强制三问 + 状态流转 + 计数熔断 + 推荐/申诉 + 完成终验。
/// <para>
/// 单次查询（一次 <c>QueryAsync</c>）持有一个实例；计数器随本轮任务的生命周期累加，
/// 是否允许收尾一律由 <see cref="EvaluateStop"/> 裁决，禁止在循环里另写一套判定。
/// </para>
/// <para>
/// 设计要点（对应用户提案）：
/// ① 产出必须过验证（3 自验）才能碰完成（5）；② 补往回走（8/7）与降级/求助（9/10）的合法出口；
/// ③ 用计数熔断 + 推荐/申诉替代平铺选项与重复确认。
/// </para>
/// </summary>
public sealed class RoundGateSession {
    /// <summary>同一任务最多重规划次数 — 超过强制转 10 求助/升级。</summary>
    public static readonly int MaxReplans = FeatureFlagCatalog.GetInt("RoundGateSession.MaxReplans"); // yaml默认 2

    /// <summary>同一缺陷最多返工次数 — 超过强制转 7 重新规划（怀疑方案本身有问题）。</summary>
    public static readonly int MaxDefectReworks = FeatureFlagCatalog.GetInt("RoundGateSession.MaxDefectReworks"); // yaml默认 2

    /// <summary>连续自验不通过次数上限 — 达到强制转 10 求助/升级。</summary>
    public static readonly int MaxSelfAcceptFailStreak = FeatureFlagCatalog.GetInt("RoundGateSession.MaxSelfAcceptFailStreak"); // yaml默认 3

    /// <summary>连续空转（无证据推进）轮次上限 — 达到强制转 7 重新规划。</summary>
    public static readonly int MaxIdleStreak = FeatureFlagCatalog.GetInt("RoundGateSession.MaxIdleStreak"); // yaml默认 2

    /// <summary>用户验收连续被驳回次数上限 — 达到强制转 7 重新规划。</summary>
    public static readonly int MaxUserRejectStreak = FeatureFlagCatalog.GetInt("RoundGateSession.MaxUserRejectStreak"); // yaml默认 2

    /// <summary>连续申诉（实选偏离推荐）次数上限 — 达到后闸门锁定推荐项。</summary>
    public static readonly int MaxAppealStreak = FeatureFlagCatalog.GetInt("RoundGateSession.MaxAppealStreak"); // yaml默认 2

    /// <summary>未提供缺陷标识时使用的默认键。</summary>
    public const string DefaultSubject = "__default__";

    private readonly Dictionary<string, int> _defectReworks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _defectClassReworks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ReviewFindingLedger _ledger;
    private readonly bool _reviewConvergenceEnabled;
    private readonly ReviewWorkflowSession? _workflow;
    private int _localReviewAttempts;
    private int _localReviewRounds;
    private int _localCleanRounds;
    private int _localChurnCount;
    private string? _lastReworkSubject;
    private HashSet<string> _lastReworkedClasses = new(StringComparer.OrdinalIgnoreCase);
    private string? _passRejectReason;

    /// <summary>
    /// 创建闸门会话。
    /// </summary>
    /// <param name="strictMode">严格模式 — 完成/降级前必须已移交用户验收（JCC_ROUND_GATE_STRICT）。</param>
    /// <param name="reviewConvergenceEnabled">是否启用审核闭环收敛护栏（JCC_REVIEW_CONVERGENCE）；关闭时保持旧行为。</param>
    /// <param name="workflow">会话级审核工作流（可空；仅在工作流子开关开启时生效）。</param>
    public RoundGateSession(bool strictMode, bool reviewConvergenceEnabled = false, ReviewWorkflowSession? workflow = null) {
        StrictMode = strictMode;
        _reviewConvergenceEnabled = reviewConvergenceEnabled;
        _workflow = reviewConvergenceEnabled && workflow is not null && JccFeatureFlags.ReviewConvergenceWorkflowEnabled ? workflow : null;
        _ledger = _workflow?.Ledger ?? new ReviewFindingLedger();
    }

    /// <summary>是否严格模式。</summary>
    public bool StrictMode { get; }

    /// <summary>是否启用审核闭环收敛护栏。</summary>
    public bool ReviewConvergenceEnabled => _reviewConvergenceEnabled;

    /// <summary>审核发现账本（收敛护栏开启时持续入账；关闭时为空账本）。</summary>
    public ReviewFindingLedger Ledger => _ledger;

    /// <summary>已计入的失败审核轮数（关闭审核收敛时恒 0；挂工作流时随工作流跨查询持久化）。</summary>
    public int ReviewRounds => _workflow?.ReviewRounds ?? _localReviewRounds;

    /// <summary>连续 clean round 数（挂工作流时随工作流跨查询持久化）。</summary>
    public int CleanRounds => _workflow?.CleanRounds ?? _localCleanRounds;

    /// <summary>churn 次数（挂工作流时随工作流跨查询持久化）。</summary>
    public int ChurnCount => _workflow?.ChurnCount ?? _localChurnCount;

    /// <summary>审核工作流（未启用/未启动时为 null）。</summary>
    public ReviewWorkflowSession? Workflow => _workflow;

    /// <summary>是否存在仍受门禁约束的审核工作流。</summary>
    public bool HasActiveReviewWorkflow => _workflow is { IsStopped: false };

    /// <summary>最近一次 3 自验 pass 被拒的原因（未被拒时为 null）。</summary>
    public string? LastPassRejectReason => _passRejectReason;

    /// <summary>上一次闸门选项（本轮尚未调用闸门时为 null）。</summary>
    public RoundGateChoice? LastChoice { get; private set; }

    /// <summary>本会话是否已获得通过的自验（3 verdict=pass）。</summary>
    public bool SelfAcceptPassed { get; private set; }

    /// <summary>本会话是否已把验收清单移交用户（4 用户验收）。</summary>
    public bool UserAcceptanceHandedOff { get; private set; }

    /// <summary>已重规划次数。</summary>
    public int ReplanCount { get; private set; }

    /// <summary>连续自验不通过次数。</summary>
    public int SelfAcceptFailStreak { get; private set; }

    /// <summary>累计自验不通过次数 — 11 放弃的失败依据，不随返工清零。</summary>
    public int FailedSelfAccepts { get; private set; }

    /// <summary>是否具备"承认失败并终止"的依据（本会话至少记录过一次 3 verdict=fail）。</summary>
    public bool HasFailureBasis => FailedSelfAccepts > 0;

    /// <summary>连续空转（无证据推进）轮次。</summary>
    public int IdleStreak { get; private set; }

    /// <summary>用户验收连续被驳回（4 之后紧跟 8）次数。</summary>
    public int UserRejectStreak { get; private set; }

    /// <summary>连续申诉（实选偏离推荐）次数。</summary>
    public int AppealStreak { get; private set; }

    /// <summary>当前生效的熔断强制项（无熔断时为 null）。</summary>
    public RoundGateFuse? Fuse { get; private set; }

    /// <summary>
    /// 读取某个缺陷的累计返工次数。
    /// </summary>
    /// <param name="subject">缺陷/子项标识；null 使用默认键。</param>
    /// <returns>累计返工次数。</returns>
    public int DefectReworkCount(string? subject) =>
        _defectReworks.TryGetValue(NormalizeSubject(subject), out var count) ? count : 0;

    /// <summary>
    /// 计算下一轮推荐选项（按状态给 1 个默认 + 2 个备选，不平铺全部选项）。
    /// </summary>
    /// <returns>推荐结果。</returns>
    public RoundGateRecommendation Recommend() {
        if (_reviewConvergenceEnabled && ReviewRounds >= ReviewWorkflowSession.MaxReviewRounds)
            return Recommend(RoundGateChoice.Replan,
                $"审核已失败 {ReviewRounds} 轮（上限 {ReviewWorkflowSession.MaxReviewRounds}）——必须以 7 重新规划",
                RoundGateChoice.Escalate, RoundGateChoice.Rework);

        if (_reviewConvergenceEnabled && ChurnCount >= ReviewWorkflowSession.MaxChurn)
            return Recommend(RoundGateChoice.Replan,
                $"审核 churn 已达 {ChurnCount}（上限 {ReviewWorkflowSession.MaxChurn}）——重新规划方案",
                RoundGateChoice.Escalate, RoundGateChoice.Rework);

        if (IdleStreak >= MaxIdleStreak)
            return Recommend(RoundGateChoice.Replan, $"连续 {IdleStreak} 轮无证据推进（空转）——强制重规划",
                RoundGateChoice.Escalate, RoundGateChoice.Continue);

        if (SelfAcceptFailStreak >= MaxSelfAcceptFailStreak)
            return Recommend(RoundGateChoice.Escalate, $"连续 {SelfAcceptFailStreak} 轮自验不通过——强制求助/升级",
                RoundGateChoice.Replan, RoundGateChoice.Rework);

        if (UserRejectStreak >= MaxUserRejectStreak)
            return Recommend(RoundGateChoice.Replan, $"用户验收连续 {UserRejectStreak} 次被驳回——强制重规划",
                RoundGateChoice.Escalate, RoundGateChoice.Rework);

        if (ReplanCount > MaxReplans)
            return Recommend(RoundGateChoice.Escalate, $"已重规划 {ReplanCount} 次（上限 {MaxReplans}）——强制求助/升级",
                RoundGateChoice.Replan, RoundGateChoice.Continue);

        return LastChoice switch {
            null => Recommend(RoundGateChoice.Continue, "任务刚开始——直接推进", RoundGateChoice.NextTodo, RoundGateChoice.Replan),
            RoundGateChoice.Continue or RoundGateChoice.NextTodo or RoundGateChoice.Rework =>
                Recommend(RoundGateChoice.SelfAccept, "本轮已有产出——先做自我阶段性验收", RoundGateChoice.Continue, RoundGateChoice.Rework),
            RoundGateChoice.SelfAccept when SelfAcceptPassed =>
                _workflow is { IsStopped: false } wf && !wf.IsConverged
                    ? Recommend(RoundGateChoice.Continue, "审核尚未收敛——派新审核鱼群复审/按类修复", RoundGateChoice.Rework, RoundGateChoice.Replan)
                    : StrictMode && !UserAcceptanceHandedOff
                        ? Recommend(RoundGateChoice.UserAccept, "严格模式：完成前必须移交用户验收", RoundGateChoice.Done, RoundGateChoice.Rework)
                        : Recommend(RoundGateChoice.Done, "自验通过——可进入完成终验", RoundGateChoice.UserAccept, RoundGateChoice.Rework),
            RoundGateChoice.SelfAccept => HasFailureBasis
                ? Recommend(RoundGateChoice.Rework, "自验未通过——先返工；若已确认修不动，可选 11 放弃并交代失败",
                    RoundGateChoice.Replan, RoundGateChoice.Abandon)
                : Recommend(RoundGateChoice.Rework, "自验未通过——先返工修正缺陷", RoundGateChoice.Replan, RoundGateChoice.UserAccept),
            RoundGateChoice.UserAccept =>
                Recommend(RoundGateChoice.Done, "用户验收已移交——进入完成终验", RoundGateChoice.SelfAccept, RoundGateChoice.Rework),
            RoundGateChoice.Replan =>
                Recommend(RoundGateChoice.Continue, "新计划已就绪——执行第一步", RoundGateChoice.NextTodo, RoundGateChoice.Escalate),
            RoundGateChoice.AwaitBackground =>
                Recommend(RoundGateChoice.SelfAccept, "后台信号到达——先验证产出", RoundGateChoice.Continue, RoundGateChoice.Degrade),
            RoundGateChoice.Degrade =>
                Recommend(RoundGateChoice.UserAccept, "降级交付需用户验收确认", RoundGateChoice.Escalate, RoundGateChoice.Replan),
            RoundGateChoice.Abandon =>
                Recommend(RoundGateChoice.BlockedReport, "本次任务已放弃——等用户指示，不要自行续做",
                    RoundGateChoice.Escalate, RoundGateChoice.Replan),
            _ => Recommend(RoundGateChoice.Continue, "上一轮已结束——新回合从头推进", RoundGateChoice.NextTodo, RoundGateChoice.Replan),
        };
    }

    /// <summary>
    /// 记录一次闸门选择 — 更新计数器、熔断与推荐偏差（申诉）。
    /// </summary>
    /// <param name="invocation">闸门调用语义。</param>
    /// <returns>本轮闸门状态快照（含推荐、申诉、熔断）。</returns>
    public RoundGateStep Record(RoundGateInvocation invocation) {
        ArgumentNullException.ThrowIfNull(invocation);

        // 偏离判定用"本次选择前"的推荐；输出推荐用"本次选择后"的状态，否则注入的下一轮推荐会滞后一格
        var baseline = Recommend();
        var isAppeal = invocation.Choice != baseline.Choice;
        AppealStreak = isAppeal ? AppealStreak + 1 : 0;

        var hasEvidence = !string.IsNullOrWhiteSpace(invocation.Evidence);
        if (hasEvidence)
            IdleStreak = 0;
        else if (RoundGatePolicy.CategoryOf(invocation.Choice) is RoundGateCategory.Execute or RoundGateCategory.Meta)
            IdleStreak++;

        _passRejectReason = null;
        var previousChoice = LastChoice;
        ApplyTransition(invocation, previousChoice);
        LastChoice = invocation.Choice;
        Fuse = ResolveFuse(invocation);

        var recommendation = Recommend();

        return new RoundGateStep {
            Choice = invocation.Choice,
            Recommendation = recommendation,
            IsAppeal = isAppeal,
            AppealLocked = AppealStreak >= MaxAppealStreak,
            Fuse = Fuse,
            Review = _reviewConvergenceEnabled ? BuildReviewSnapshot() : null,
        };
    }

    private RoundGateReviewSnapshot BuildReviewSnapshot() => new() {
        ReviewRounds = ReviewRounds,
        CleanRounds = CleanRounds,
        ChurnCount = ChurnCount,
        FindingRepeats = _ledger.FindingRepeats,
        PreExistingCount = _ledger.PreExistingCount,
        NitCount = _ledger.NitCount,
        LedgerSummary = _ledger.BuildSummary(),
        WorkflowPhase = _workflow?.Phase,
        Mode = _workflow?.Mode,
        LastReviewerRun = _workflow?.LastReviewerRun,
        PassRejectReason = _passRejectReason,
        WorkflowStatus = _workflow is null ? null : $"{_workflow.BuildStatusLine()}｜{_workflow.LastStatusNote ?? "-"}",
    };

    /// <summary>
    /// 收尾裁决 — 未过验证链/熔断未处理/非出口选项一律拦截，并给出可执行的原因与改选指引。
    /// </summary>
    /// <param name="required">本查询是否启用闸门。</param>
    /// <returns>裁决结果。</returns>
    public RoundGateStopVerdict EvaluateStop(bool required) {
        if (!required)
            return RoundGateStopVerdict.Allow;

        // 审核鱼群异步回抛：仅「运行中等待回抛」允许结束本轮（formation.yml 禁止 await/poll）；
        // 有金鱼失败进入 AwaitingReplace 时不得借 PendingSwarmId 逃逸收尾，必须 replace 补齐。
        if (_workflow is { Phase: ReviewWorkflowPhase.AwaitingReviewResults, PendingSwarmId: not null })
            return RoundGateStopVerdict.Allow;
        if (_workflow is { IsStopped: false, Phase: ReviewWorkflowPhase.AwaitingReplace } replacing
            && replacing.TryGetStopBlock(out var replaceBlock))
            return RoundGateStopVerdict.Block(replaceBlock);

        if (LastChoice is not { } recorded) {
            if (_workflow is { IsStopped: false } awaitingWorkflow && awaitingWorkflow.TryGetStopBlock(out var awaitingBlock))
                return RoundGateStopVerdict.Block(awaitingBlock);
            return RoundGateStopVerdict.Block($"你还没有调用 {RoundGatePolicy.ToolName} 选择下一步。");
        }

        if (!RoundGatePolicy.IsExitChoice(recorded)) {
            if (_passRejectReason is { } rejectReason)
                return RoundGateStopVerdict.Block(rejectReason);
            if (_workflow is { IsStopped: false } activeWorkflow && activeWorkflow.TryGetStopBlock(out var workflowBlock))
                return RoundGateStopVerdict.Block(workflowBlock);
            return RoundGateStopVerdict.Block(
                $"{RoundGatePolicy.Describe(recorded)} 是中间态，不允许收尾；产出必须先过 3 自验，完成只能选 5 完成。");
        }

        return EvaluateExitStop(recorded);
    }

    private RoundGateStopVerdict EvaluateExitStop(RoundGateChoice recorded) {
        if (Fuse is { } fuse && recorded != fuse.ForcedChoice)
            return RoundGateStopVerdict.Block($"熔断生效：{fuse.Reason}；必须改选 {RoundGatePolicy.Describe(fuse.ForcedChoice)}。");

        if (recorded == RoundGateChoice.AwaitBackground && _workflow is { IsStopped: false } currentWorkflow
            && (currentWorkflow.Phase != ReviewWorkflowPhase.AwaitingReviewResults || currentWorkflow.PendingSwarmId is null)) {
            if (currentWorkflow.TryGetStopBlock(out var awaitBlock))
                return RoundGateStopVerdict.Block($"6 等候后台被拒：当前没有待回抛的审核鱼群。{awaitBlock}");
        }

        if (recorded == RoundGateChoice.Done) {
            if (_workflow is { IsStopped: false, IsConverged: false } unconvergedWorkflow) {
                var block = unconvergedWorkflow.TryGetStopBlock(out var unconvergedBlock)
                    ? unconvergedBlock
                    : $"5 完成被拒：审核工作流尚未收敛（当前阶段：{unconvergedWorkflow.Phase}，连续 clean {unconvergedWorkflow.CleanRounds}/{ReviewWorkflowSession.CleanRoundsToConverge}）。";
                return RoundGateStopVerdict.Block(block);
            }

            if (!SelfAcceptPassed)
                return RoundGateStopVerdict.Block("5 完成被拒：本会话还没有通过的自验（3 + verdict=pass），先逐条对照原始需求自验。");

            if (StrictMode && !UserAcceptanceHandedOff)
                return RoundGateStopVerdict.Block("严格模式：完成前必须先选 4 用户验收，把 ○ 待用户验收清单移交用户。");
        }

        if (recorded == RoundGateChoice.Degrade && !UserAcceptanceHandedOff)
            return RoundGateStopVerdict.Block("9 降级交付被拒：先选 4 用户验收，把降级方案、取舍与影响移交用户确认。");

        if (recorded == RoundGateChoice.Abandon) {
            if (!HasFailureBasis)
                return RoundGateStopVerdict.Block(
                    "11 放弃被拒：本会话还没有失败记录（3 verdict=fail）。先把失败讲清楚，别把放弃当成免验证出口。");

            if (StrictMode && !UserAcceptanceHandedOff)
                return RoundGateStopVerdict.Block(
                    "严格模式：放弃前必须先选 4 用户验收，把失败报告与残留影响移交用户。");
        }

        return RoundGateStopVerdict.Allow;
    }

    private void ApplyTransition(RoundGateInvocation invocation, RoundGateChoice? previous) {
        switch (invocation.Choice) {
            case RoundGateChoice.Continue:
            case RoundGateChoice.NextTodo:
                SelfAcceptPassed = false;
                UserAcceptanceHandedOff = false;
                break;

            case RoundGateChoice.SelfAccept:
                if (!_reviewConvergenceEnabled) {
                    SelfAcceptPassed = invocation.Verdict == RoundGateVerdict.Pass;
                    SelfAcceptFailStreak = invocation.Verdict == RoundGateVerdict.Fail ? SelfAcceptFailStreak + 1 : 0;
                    if (invocation.Verdict == RoundGateVerdict.Fail)
                        FailedSelfAccepts++;
                    if (invocation.Verdict == RoundGateVerdict.Pass)
                        UserRejectStreak = 0;
                    break;
                }
                ApplyReviewSelfAccept(invocation, previous);
                break;

            case RoundGateChoice.UserAccept:
                // 4 只是"把 ○ 清单移交用户"，不等于用户已通过；驳回计数留给 4 之后紧跟的 8
                UserAcceptanceHandedOff = true;
                if (_reviewConvergenceEnabled)
                    _ledger.SettleOpen(CurrentAttempt);
                break;

            case RoundGateChoice.Rework:
                SelfAcceptPassed = false;
                UserAcceptanceHandedOff = false;
                if (!_reviewConvergenceEnabled) {
                    SelfAcceptFailStreak = 0;
                    CountDefectRework(invocation.Subject);
                } else {
                    ApplyReviewRework(invocation);
                }
                UserRejectStreak = previous == RoundGateChoice.UserAccept ? UserRejectStreak + 1 : 0;
                break;

            case RoundGateChoice.Replan:
                ReplanCount++;
                SelfAcceptPassed = false;
                SelfAcceptFailStreak = 0;
                UserAcceptanceHandedOff = false;
                if (_reviewConvergenceEnabled) {
                    if (_workflow is not null)
                        _workflow.Stop();
                    else
                        _localReviewRounds = 0;
                }
                break;

            default:
                ApplyTerminalChoice(invocation.Choice);
                break;
        }
    }

    private void ApplyTerminalChoice(RoundGateChoice choice) {
        if (!_reviewConvergenceEnabled)
            return;
        if (choice is not (RoundGateChoice.Degrade or RoundGateChoice.Escalate or RoundGateChoice.Abandon or RoundGateChoice.BlockedReport))
            return;
        if (choice == RoundGateChoice.Degrade)
            _ledger.SettleOpen(CurrentAttempt);
        _workflow?.Stop();
    }

    private void ApplyReviewSelfAccept(RoundGateInvocation invocation, RoundGateChoice? previous) {
        var entries = ReviewFindingLedger.ParseDefectEntries(invocation.DefectClass, invocation.DefectSeverity ?? FindingSeverity.Major);
        var origin = invocation.FindingOrigin ?? FindingOrigin.Introduced;
        if (invocation.Verdict == RoundGateVerdict.Fail) {
            ApplyReviewSelfAcceptFail(invocation, entries, origin, previous);
            return;
        }
        if (invocation.Verdict == RoundGateVerdict.Pass)
            ApplyReviewSelfAcceptPass(invocation, entries, origin);
        else
            SelfAcceptPassed = false;
    }

    private void ApplyReviewSelfAcceptFail(
        RoundGateInvocation invocation, IReadOnlyList<ReviewDefectEntry> entries, FindingOrigin origin, RoundGateChoice? previous) {
        var effectiveEntries = entries;
        if (effectiveEntries.Count == 0)
            effectiveEntries = new List<ReviewDefectEntry> { new("未分类", FindingSeverity.Major) };
        var attempt = NextReviewAttempt();
        var failResult = _ledger.RecordFail(effectiveEntries, origin, invocation.Evidence, attempt, ParseSources(invocation.Sources));
        var lastReworkSubject = _workflow?.LastReworkSubject ?? _lastReworkSubject;
        var lastReworkedClasses = _workflow?.LastReworkedClasses ?? (IReadOnlySet<string>)_lastReworkedClasses;
        var hasReworkMark = lastReworkSubject is not null || lastReworkedClasses.Count > 0;
        var afterRework = _workflow is not null || previous == RoundGateChoice.Rework;
        var subjectMatches = string.IsNullOrWhiteSpace(invocation.Subject)
            || string.Equals(NormalizeSubject(invocation.Subject), NormalizeSubject(lastReworkSubject), StringComparison.OrdinalIgnoreCase);
        if (afterRework && hasReworkMark && subjectMatches
            && failResult.HasIntroducedBlocking
            && failResult.MatchedClasses.Any(c => !lastReworkedClasses.Contains(c))) {
            if (_workflow is not null)
                _workflow.NotifyChurn();
            else
                _localChurnCount++;
        }
        _workflow?.ClearReworkMark();
        _lastReworkSubject = null;
        _lastReworkedClasses.Clear();
        if (failResult.HasIntroducedBlocking) {
            if (_workflow is not null)
                _workflow.NotifyReviewFail();
            else
                _localReviewRounds++;
        }
        SelfAcceptPassed = false;
        SelfAcceptFailStreak++;
        FailedSelfAccepts++;
    }

    private void ApplyReviewSelfAcceptPass(
        RoundGateInvocation invocation, IReadOnlyList<ReviewDefectEntry> entries, FindingOrigin origin) {
        var attempt = NextReviewAttempt();
        string? reject = null;
        if (entries.Count > 0) {
            var passEntries = _ledger.RecordFail(entries, origin, invocation.Evidence, attempt, ParseSources(invocation.Sources));
            if (passEntries.HasIntroducedBlocking)
                reject = $"3 自验 pass 被拒：本轮同时列出了未关闭的 blocker/major；pass 只能不带阻塞项或只列 nit/存量。";
        }
        if (reject is null && _workflow is { } workflow) {
            var decision = workflow.EvaluateSelfAcceptPass();
            if (!decision.Allowed)
                reject = decision.Reason;
        }
        if (reject is not null) {
            SelfAcceptPassed = false;
            _passRejectReason = reject;
            _workflow?.Reject(reject);
            return;
        }

        _ledger.MarkPassed(CurrentAttempt);
        SelfAcceptPassed = true;
        SelfAcceptFailStreak = 0;
        UserRejectStreak = 0;
        if (_workflow is null)
            _localCleanRounds++;
    }

    private void ApplyReviewRework(RoundGateInvocation invocation) {
        var parsed = ReviewFindingLedger.ParseDefectEntries(invocation.DefectClass, invocation.DefectSeverity ?? FindingSeverity.Major);
        var classes = parsed.Select(e => e.ClassName).Where(c => c.Length > 0).ToList();
        if (classes.Count == 0 && !string.IsNullOrWhiteSpace(invocation.Subject))
            classes.Add(invocation.Subject.Trim());
        if (classes.Count == 0)
            classes.Add("未分类");
        var attempt = _workflow?.ReviewAttempts ?? _localReviewAttempts;
        if (attempt == 0)
            attempt = NextReviewAttempt();
        _lastReworkSubject = string.IsNullOrWhiteSpace(invocation.Subject) ? classes[0] : invocation.Subject;
        _lastReworkedClasses = new HashSet<string>(classes, StringComparer.OrdinalIgnoreCase);
        _ledger.RecordRework(classes, attempt);
        if (_workflow is not null) {
            _workflow.RecordRework(invocation.Subject, classes);
        } else {
            foreach (var className in classes)
                _defectClassReworks[className] = (_defectClassReworks.TryGetValue(className, out var count) ? count : 0) + 1;
        }
        _workflow?.NotifyRework();
    }

    private void CountDefectRework(string? subject) {
        var key = NormalizeSubject(subject);
        _defectReworks[key] = DefectReworkCount(subject) + 1;
    }

    /// <summary>
    /// 熔断粘性解析 — 新熔断优先；旧熔断只有"已改选强制项"才解除，防止换个证据就绕过强制转出。
    /// </summary>
    private RoundGateFuse? ResolveFuse(RoundGateInvocation invocation) {
        if (EvaluateFuse(invocation) is { } computed)
            return computed;

        return Fuse is { } previous && invocation.Choice != previous.ForcedChoice ? previous : null;
    }

    private RoundGateFuse? EvaluateFuse(RoundGateInvocation invocation) {
        if (ReplanCount > MaxReplans)
            return FuseTo(RoundGateChoice.Escalate,
                $"重规划已 {ReplanCount} 次（上限 {MaxReplans}）— 方案层面需要外部输入");

        if (_reviewConvergenceEnabled) {
            if (ReviewRounds >= ReviewWorkflowSession.MaxReviewRounds)
                return FuseTo(RoundGateChoice.Replan,
                    $"审核失败轮已达 {ReviewRounds}（上限 {ReviewWorkflowSession.MaxReviewRounds}）— 强制重新规划");

            if (ChurnCount >= ReviewWorkflowSession.MaxChurn)
                return FuseTo(RoundGateChoice.Replan,
                    $"审核 churn 已达 {ChurnCount}（上限 {ReviewWorkflowSession.MaxChurn}）— 同一返工项又出现新类，强制重新规划");

            var maxClassReworks = _workflow?.MaxClassReworkCount() ?? 0;
            if (_workflow is null) {
                foreach (var count in _defectClassReworks.Values)
                    maxClassReworks = Math.Max(maxClassReworks, count);
            }
            if (maxClassReworks > MaxDefectReworks)
                return FuseTo(RoundGateChoice.Replan,
                    $"同类缺陷已返工 {maxClassReworks} 次（上限 {MaxDefectReworks}）— 怀疑方案本身有问题");
        } else {
            var defectCount = DefectReworkCount(invocation.Subject);
            if (defectCount > MaxDefectReworks)
                return FuseTo(RoundGateChoice.Replan,
                    $"缺陷 {NormalizeSubject(invocation.Subject)} 已返工 {defectCount} 次（上限 {MaxDefectReworks}）— 怀疑方案本身有问题");
        }

        if (SelfAcceptFailStreak >= MaxSelfAcceptFailStreak)
            return FuseTo(RoundGateChoice.Escalate,
                $"自验连续 {SelfAcceptFailStreak} 轮不通过 — 需要外部帮助");

        if (UserRejectStreak >= MaxUserRejectStreak)
            return FuseTo(RoundGateChoice.Replan,
                $"用户验收连续 {UserRejectStreak} 次被驳回 — 重新规划交付物");

        if (IdleStreak >= MaxIdleStreak)
            return FuseTo(RoundGateChoice.Replan,
                $"连续 {IdleStreak} 轮没有可验证证据（空转）— 重新规划");

        return null;
    }

    private static RoundGateFuse FuseTo(RoundGateChoice forced, string reason) => new() {
        ForcedChoice = forced,
        Reason = reason,
    };

    private static RoundGateRecommendation Recommend(
        RoundGateChoice choice, string reason, RoundGateChoice firstAlternative, RoundGateChoice secondAlternative) => new() {
        Choice = choice,
        Reason = reason,
        Alternatives = [firstAlternative, secondAlternative],
    };

    private int CurrentAttempt => _workflow?.ReviewAttempts ?? _localReviewAttempts;

    private int NextReviewAttempt() => _workflow?.NextReviewAttempt() ?? ++_localReviewAttempts;

    private static string[]? ParseSources(string? raw) {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var sources = raw.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return sources.Length == 0 ? null : sources;
    }

    private static string NormalizeSubject(string? subject) =>
        string.IsNullOrWhiteSpace(subject) ? DefaultSubject : subject.Trim();
}

/// <summary>
/// 闸门推荐结果 — 一个默认 + 若干备选（不平铺全部选项）。
/// </summary>
public sealed record RoundGateRecommendation {
    /// <summary>推荐选项。</summary>
    public RoundGateChoice Choice { get; init; } = RoundGateChoice.Continue;

    /// <summary>推荐依据。</summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>备选选项。</summary>
    public IReadOnlyList<RoundGateChoice> Alternatives { get; init; } = [];
}

/// <summary>
/// 熔断强制项 — 计数触顶后必须转出的选项。
/// </summary>
public sealed record RoundGateFuse {
    /// <summary>强制转入的选项。</summary>
    public RoundGateChoice ForcedChoice { get; init; } = RoundGateChoice.Replan;

    /// <summary>熔断原因。</summary>
    public string Reason { get; init; } = string.Empty;
}

/// <summary>
/// 一次闸门记录后的状态快照。
/// </summary>
public sealed record RoundGateStep {
    /// <summary>本轮实选选项。</summary>
    public RoundGateChoice Choice { get; init; }

    /// <summary>闸门给出的推荐选项。</summary>
    public RoundGateRecommendation Recommendation { get; init; } = new();

    /// <summary>实选是否偏离推荐（申诉）。</summary>
    public bool IsAppeal { get; init; }

    /// <summary>申诉是否已超过上限（闸门开始锁定推荐项）。</summary>
    public bool AppealLocked { get; init; }

    /// <summary>当前生效的熔断强制项。</summary>
    public RoundGateFuse? Fuse { get; init; }

    /// <summary>审核收敛护栏快照（JCC_REVIEW_CONVERGENCE 关闭时为 null）。</summary>
    public RoundGateReviewSnapshot? Review { get; init; }
}

/// <summary>
/// 审核收敛护栏状态快照 — 并入闸门工具结果的状态提示（账本摘要 / 轮数 / 工作流阶段 / pass 被拒原因）。
/// </summary>
public sealed record RoundGateReviewSnapshot {
    /// <summary>已计入的失败审核轮数。</summary>
    public int ReviewRounds { get; init; }

    /// <summary>连续 clean round 数。</summary>
    public int CleanRounds { get; init; }

    /// <summary>churn 次数。</summary>
    public int ChurnCount { get; init; }

    /// <summary>跨轮重复报的类数量。</summary>
    public int FindingRepeats { get; init; }

    /// <summary>存量问题数量。</summary>
    public int PreExistingCount { get; init; }

    /// <summary>nit 数量。</summary>
    public int NitCount { get; init; }

    /// <summary>账本单行摘要（未关闭 / 已修 / settle / 存量 / 重复 / nit）。</summary>
    public string LedgerSummary { get; init; } = string.Empty;

    /// <summary>当前审核工作流阶段（未启动工作流时为 null）。</summary>
    public ReviewWorkflowPhase? WorkflowPhase { get; init; }

    /// <summary>当前鱼群规模档位（未启动工作流时为 null）。</summary>
    public ReviewerMode? Mode { get; init; }

    /// <summary>最近一次审核运行状态（未启动工作流时为 null）。</summary>
    public ReviewerRunState? LastReviewerRun { get; init; }

    /// <summary>本次 3 自验 pass 被拒原因（未被拒为 null）。</summary>
    public string? PassRejectReason { get; init; }

    /// <summary>工作流单行状态与最近说明（未启动工作流时为 null）。</summary>
    public string? WorkflowStatus { get; init; }
}

/// <summary>
/// 收尾裁决结果。
/// </summary>
public sealed record RoundGateStopVerdict {
    /// <summary>允许收尾。</summary>
    public static RoundGateStopVerdict Allow { get; } = new() { Allowed = true };

    /// <summary>是否允许本轮停止。</summary>
    public bool Allowed { get; init; }

    /// <summary>拦截原因（允许时为 null）。</summary>
    public string? Reason { get; init; }

    /// <summary>构造拦截结果。</summary>
    /// <param name="reason">拦截原因。</param>
    /// <returns>拦截裁决。</returns>
    public static RoundGateStopVerdict Block(string reason) => new() { Allowed = false, Reason = reason };
}
