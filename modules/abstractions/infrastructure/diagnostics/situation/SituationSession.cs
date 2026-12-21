namespace Infrastructure.Diagnostics;

/// <summary>
/// 一次查询/会话的显式感知会话 — 驱动 OS/项目/Git/会话环境/人类意图五个状态机，
/// 并提供查询首步与收尾所需的受控转换（DSG075 / ADR 0237）。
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
        intent.ObserveIntent();
        var canAct = string.IsNullOrEmpty(result.CollectionError);
        var note = canAct
            ? $"host={result.Snapshot.Host.HostKey}; cwd={result.Snapshot.Host.WorkingDirectory}; os={osMachine.State}; project={projectState}; git={gitState}"
            : $"blocked: {result.CollectionError}";
        intent.CompletePreconditions(canAct, note);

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

    /// <summary>前置条件满足时开始行为；未满足（Blocked）返回 false。</summary>
    public bool TryStartAction() => Intent.CanAct && Intent.StartAction();

    /// <summary>
    /// 查询收尾：强制走完 行为结束 → 清理 → 审核 才能到终态；不跳步。
    /// </summary>
    public IntentPerceptionState FinalizeAtEnd(bool switchAlertDelivered) {
        if (Intent.State == IntentPerceptionState.Ready)
            TryStartAction();
        if (Intent.State == IntentPerceptionState.Acting)
            Intent.FinishAction(succeeded: true);
        if (Intent.State == IntentPerceptionState.CleaningUp)
            Intent.FinishCleanup("transient-state-released");
        if (Intent.State == IntentPerceptionState.Reviewing) {
            var reviewPassed = !Unavailable
                && !string.IsNullOrEmpty(Anchor.Host)
                && OsState is OsPerceptionState.Ready or OsPerceptionState.Degraded
                && ProjectState is ProjectPerceptionState.Ready or ProjectPerceptionState.Degraded
                && GitState is GitPerceptionState.Ready or GitPerceptionState.Degraded
                && (!Switch.HasChanges || switchAlertDelivered);
            var reviewNote = reviewPassed ? "flows-terminal;anchor-recorded" : "switch-alert-undelivered-or-probe-incomplete";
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