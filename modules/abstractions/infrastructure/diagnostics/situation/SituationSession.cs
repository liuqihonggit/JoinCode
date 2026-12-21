namespace Infrastructure.Diagnostics;

/// <summary>
/// 一次查询/会话的显式感知会话 — 机器感知（OS/项目/Git/会话环境）由主机探测驱动；
/// 人类意图感知由 LLM 填写语义报告驱动，主机只观察行为并执行清理/审核（DSG075 / ADR 0237）。
/// </summary>
public sealed class SituationSession {
    /// <summary>客观事实快照。</summary>
    public required SituationSnapshot Snapshot { get; init; }
    /// <summary>与上一锚点的比较结果。</summary>
    public required SituationSwitch Switch { get; init; }
    /// <summary>本次生成的锚点。</summary>
    public required SituationAnchor Anchor { get; init; }
    /// <summary>会话环境状态（FirstSeen/Stable/Switched）。</summary>
    public required SessionEnvironmentState EnvironmentState { get; init; }
    /// <summary>OS 感知终态。</summary>
    public required OsPerceptionState OsState { get; init; }
    /// <summary>项目感知终态。</summary>
    public required ProjectPerceptionState ProjectState { get; init; }
    /// <summary>Git 感知终态。</summary>
    public required GitPerceptionState GitState { get; init; }
    /// <summary>人类意图感知状态机（前置条件→行为→清理→审核）。</summary>
    public required IntentPerceptionMachine Intent { get; init; }
    /// <summary>OS 降级原因。</summary>
    public string OsError { get; init; } = string.Empty;
    /// <summary>项目降级原因。</summary>
    public string ProjectError { get; init; } = string.Empty;
    /// <summary>Git 降级原因。</summary>
    public string GitError { get; init; } = string.Empty;
    /// <summary>整体采集失败原因。</summary>
    public string CollectionError { get; init; } = string.Empty;

    /// <summary>整体探测是否不可用（采集异常，意图被阻塞）。</summary>
    public bool Unavailable => !string.IsNullOrEmpty(CollectionError);

    /// <summary>采集现状并驱动全部感知状态机（除查询取消外不抛出）。</summary>
    public static async Task<SituationSession> CollectAsync(
        string? workingDirectory, SituationAnchor? previous, CancellationToken cancellationToken = default, SituationProbe? probe = null) {
        var result = await (probe ?? SituationProbe.Default).CollectAsync(workingDirectory, previous, cancellationToken).ConfigureAwait(false);
        return FromProbeResult(result);
    }

    /// <summary>由探测结果构建会话并推进 OS/项目/Git/环境/意图状态机（测试可直接调用）。</summary>
    public static SituationSession FromProbeResult(SituationProbeResult result) {
        ArgumentNullException.ThrowIfNull(result);

        var environmentMachine = new SessionEnvironmentMachine();
        var environmentState = environmentMachine.Evaluate(result.Switch);

        var osMachine = new OsPerceptionMachine();
        osMachine.Run(
            result.Snapshot.PythonVersion,
            result.Snapshot.PowerShellVersion,
            string.IsNullOrEmpty(result.OsError) ? null : result.OsError);

        var projectMachine = DriveProjectMachine(result.ProjectErrorStage, result.ProjectError);

        var gitMachine = new GitPerceptionMachine();
        gitMachine.Run(
            versionProbed: string.IsNullOrEmpty(result.GitError),
            repositoryProbed: string.IsNullOrEmpty(result.GitError),
            error: string.IsNullOrEmpty(result.GitError) ? null : result.GitError);

        var projectState = projectMachine.State;
        var gitState = gitMachine.State;
        var intent = new IntentPerceptionMachine();
        // 意图语义只能由 LLM 填写：机器探测完成只暴露填写要求，不伪造 ObserveIntent/前置条件结论。
        intent.RequestReport();

        return new SituationSession {
            Snapshot = result.Snapshot,
            Switch = result.Switch,
            Anchor = result.Anchor,
            EnvironmentState = environmentState,
            OsState = osMachine.State,
            ProjectState = projectState,
            GitState = gitState,
            Intent = intent,
            OsError = result.OsError,
            ProjectError = result.ProjectError,
            GitError = result.GitError,
            CollectionError = result.CollectionError,
        };
    }

    /// <summary>按失败阶段驱动项目状态机，步骤顺序固定，不允许跳步。</summary>
    private static ProjectPerceptionMachine DriveProjectMachine(string errorStage, string error) {
        var machine = new ProjectPerceptionMachine();
        machine.Begin();
        if (errorStage == "kind") { machine.Fail(error); return machine; }
        machine.KindDetected();
        if (errorStage == "language") { machine.Fail(error); return machine; }
        machine.LanguageDetected();
        if (errorStage == "toolchain") { machine.Fail(error); return machine; }
        machine.ToolchainChecked();
        if (errorStage == "history") { machine.Fail(error); return machine; }
        machine.HistoryRead();
        if (errorStage == "docs") { machine.Fail(error); return machine; }
        machine.DocsRead();
        return machine;
    }

    /// <summary>接收 LLM 填写的意图语义报告并推进意图状态机（不相关→Skipped；相关→Ready/Blocked）。</summary>
    public bool ApplyModelIntentReport(LlmIntentPerceptionReport report) => Intent.ApplyModelReport(report);

    /// <summary>前置条件满足时开始行为；未满足（Blocked）返回 false。</summary>
    public bool TryStartAction() => Intent.CanAct && Intent.StartAction();

    /// <summary>
    /// 查询收尾：LLM 未填写记 Ignored、主动不相关记 Skipped、前置阻塞记 Blocked；
    /// 报告就绪但从未观察到真实行为记 Ignored（不伪造 Acting）；
    /// 只有已进入行为的状态才走完 行为结束 → 清理 → 审核。
    /// </summary>
    /// <param name="switchAlertDelivered">环境切换提醒是否已送达。</param>
    /// <param name="actionSucceeded">主机观察到的行为是否成功（无失败工具调用；直接回复视为成功）。</param>
    public IntentPerceptionState FinalizeAtEnd(bool switchAlertDelivered, bool actionSucceeded = true) {
        if (Intent.State == IntentPerceptionState.AwaitingReport)
            Intent.MarkUnreported();
        if (Intent.State == IntentPerceptionState.Ready)
            Intent.AbandonUnobservedAction();
        if (Intent.State == IntentPerceptionState.Acting)
            Intent.FinishAction(actionSucceeded);
        if (Intent.State == IntentPerceptionState.CleaningUp)
            Intent.FinishCleanup("transient-state-released");
        if (Intent.State == IntentPerceptionState.Reviewing) {
            var reviewPassed = !Unavailable
                && Intent.ActionSucceeded
                && !string.IsNullOrEmpty(Anchor.Host)
                && OsState is OsPerceptionState.Ready or OsPerceptionState.Degraded
                && ProjectState is ProjectPerceptionState.Ready or ProjectPerceptionState.Degraded
                && GitState is GitPerceptionState.Ready or GitPerceptionState.Degraded
                && (!Switch.HasChanges || switchAlertDelivered);
            var reviewNote = reviewPassed
                ? "flows-terminal;anchor-recorded"
                : !Intent.ActionSucceeded ? "action-failed" : "switch-alert-undelivered-or-probe-incomplete";
            Intent.FinishReview(reviewPassed, reviewNote);
        }
        return Intent.State;
    }

    /// <summary>环境是否在本次查询期间切换（对比缓存主机与当前主机）。</summary>
    public bool IsHostChangedNow(out SituationHost current) {
        current = SituationHost.Capture(Snapshot.Host.WorkingDirectory);
        return !string.Equals(current.HostKey, Snapshot.Host.HostKey, StringComparison.OrdinalIgnoreCase);
    }
}