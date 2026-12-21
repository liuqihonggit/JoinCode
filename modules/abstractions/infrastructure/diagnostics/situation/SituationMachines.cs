namespace Infrastructure.Diagnostics;

/// <summary>人类意图感知流程状态 — 等待 LLM 填写 → 前置条件 → 行为 → 清理 → 审核。</summary>
public enum IntentPerceptionState {
    /// <summary>尚未暴露填写要求。</summary>
    Idle,
    /// <summary>机器事实已就绪，等待 LLM 填写意图/相关性/前置条件（LLM 可以不填）。</summary>
    AwaitingReport,
    /// <summary>LLM 判定当前任务与流程感知无关，主动跳过。</summary>
    Skipped,
    /// <summary>LLM 未填写（没听指令），主机诚实记为忽略而非假装完成。</summary>
    Ignored,
    /// <summary>正在检查行为前置条件。</summary>
    CheckingPreconditions,
    /// <summary>前置条件满足，允许执行行为。</summary>
    Ready,
    /// <summary>前置条件不满足，禁止执行行为。</summary>
    Blocked,
    /// <summary>行为执行中。</summary>
    Acting,
    /// <summary>行为已结束，正在清理。</summary>
    CleaningUp,
    /// <summary>清理完成，正在审核。</summary>
    Reviewing,
    /// <summary>审核通过（终态）。</summary>
    Completed,
    /// <summary>审核未通过（终态）。</summary>
    Failed,
}

/// <summary>LLM 填写的意图感知报告 — 语义部分由模型负责，结构行为由主机观察。</summary>
/// <param name="Relevant">当前任务是否与流程感知相关（LLM 判定）。</param>
/// <param name="PreconditionMet">LLM 认为前置条件是否满足。</param>
/// <param name="Intent">一句话任务意图。</param>
/// <param name="Note">前置条件/不相关原因备注。</param>
public sealed record LlmIntentPerceptionReport(
    bool Relevant,
    bool PreconditionMet,
    string Intent = "",
    string Note = "");

/// <summary>人类意图感知流程事件。</summary>
public enum IntentPerceptionEvent {
    /// <summary>向 LLM 暴露填写要求。</summary>
    ReportRequested,
    /// <summary>LLM 判定不相关，主动跳过。</summary>
    IntentIrrelevant,
    /// <summary>LLM 未填写且本轮结束。</summary>
    ReportIgnored,
    /// <summary>观察到用户意图。</summary>
    IntentSeen,
    /// <summary>前置条件满足。</summary>
    PreconditionsMet,
    /// <summary>前置条件不满足。</summary>
    PreconditionsBlocked,
    /// <summary>重新检查前置条件。</summary>
    RecheckPreconditions,
    /// <summary>开始行为（仅 Ready 允许）。</summary>
    ActionStarted,
    /// <summary>行为结束。</summary>
    ActionFinished,
    /// <summary>LLM 报告就绪但查询结束仍未观察到任何真实行为（不伪造 Acting）。</summary>
    ActionNotObserved,
    /// <summary>清理完成。</summary>
    CleanupFinished,
    /// <summary>审核通过。</summary>
    ReviewPassed,
    /// <summary>审核未通过。</summary>
    ReviewFailed,
    /// <summary>重置到空闲态。</summary>
    Reset,
}

/// <summary>意图感知状态机上下文。</summary>
public sealed class IntentPerceptionContext : FsmContext {
    /// <summary>LLM 填写的意图摘要。</summary>
    public string IntentSummary { get; set; } = string.Empty;
    /// <summary>LLM 判定是否相关。</summary>
    public bool Relevant { get; set; }
    /// <summary>LLM 判定前置条件是否满足。</summary>
    public bool PreconditionMet { get; set; }
    /// <summary>前置条件备注。</summary>
    public string PreconditionNote { get; set; } = string.Empty;
    /// <summary>清理备注。</summary>
    public string CleanupNote { get; set; } = string.Empty;
    /// <summary>审核备注。</summary>
    public string ReviewNote { get; set; } = string.Empty;
    /// <summary>行为备注（如未观察到行为的原因）。</summary>
    public string ActionNote { get; set; } = string.Empty;
    /// <summary>行为是否成功。</summary>
    public bool ActionSucceeded { get; set; }
}

/// <summary>
/// 人类意图感知状态机 — 语义字段只接受 LLM 填写；主机观察行为并执行清理/审核。
/// <para>LLM 不填时停在 AwaitingReport，收尾记 Ignored；LLM 判定不相关记 Skipped；
/// 只有 LLM 报告相关且前置条件满足才进入 Ready→Acting→CleaningUp→Reviewing。</para>
/// </summary>
[FsmStateMachine(typeof(IntentPerceptionState), typeof(IntentPerceptionEvent), IntentPerceptionState.Idle)]
[Transition(IntentPerceptionState.Idle, IntentPerceptionEvent.ReportRequested, IntentPerceptionState.AwaitingReport)]
[Transition(IntentPerceptionState.AwaitingReport, IntentPerceptionEvent.IntentSeen, IntentPerceptionState.CheckingPreconditions)]
[Transition(IntentPerceptionState.AwaitingReport, IntentPerceptionEvent.IntentIrrelevant, IntentPerceptionState.Skipped)]
[Transition(IntentPerceptionState.AwaitingReport, IntentPerceptionEvent.ReportIgnored, IntentPerceptionState.Ignored)]
[Transition(IntentPerceptionState.CheckingPreconditions, IntentPerceptionEvent.PreconditionsMet, IntentPerceptionState.Ready)]
[Transition(IntentPerceptionState.CheckingPreconditions, IntentPerceptionEvent.PreconditionsBlocked, IntentPerceptionState.Blocked)]
[Transition(IntentPerceptionState.Blocked, IntentPerceptionEvent.RecheckPreconditions, IntentPerceptionState.CheckingPreconditions)]
[Transition(IntentPerceptionState.Blocked, IntentPerceptionEvent.IntentIrrelevant, IntentPerceptionState.Skipped)]
[Transition(IntentPerceptionState.Blocked, IntentPerceptionEvent.Reset, IntentPerceptionState.Idle)]
[Transition(IntentPerceptionState.Skipped, IntentPerceptionEvent.Reset, IntentPerceptionState.Idle)]
[Transition(IntentPerceptionState.Ignored, IntentPerceptionEvent.Reset, IntentPerceptionState.Idle)]
[Transition(IntentPerceptionState.Ready, IntentPerceptionEvent.ActionStarted, IntentPerceptionState.Acting)]
[Transition(IntentPerceptionState.Ready, IntentPerceptionEvent.ActionNotObserved, IntentPerceptionState.Ignored)]
[Transition(IntentPerceptionState.Acting, IntentPerceptionEvent.ActionFinished, IntentPerceptionState.CleaningUp)]
[Transition(IntentPerceptionState.CleaningUp, IntentPerceptionEvent.CleanupFinished, IntentPerceptionState.Reviewing)]
[Transition(IntentPerceptionState.Reviewing, IntentPerceptionEvent.ReviewPassed, IntentPerceptionState.Completed)]
[Transition(IntentPerceptionState.Reviewing, IntentPerceptionEvent.ReviewFailed, IntentPerceptionState.Failed)]
[Transition(IntentPerceptionState.Completed, IntentPerceptionEvent.Reset, IntentPerceptionState.Idle)]
[Transition(IntentPerceptionState.Failed, IntentPerceptionEvent.Reset, IntentPerceptionState.Idle)]
public sealed partial class IntentPerceptionMachine {
    private readonly IntentPerceptionContext _ctx = new();
    private readonly Fsm<IntentPerceptionState, IntentPerceptionEvent> _fsm;

    /// <summary>创建意图感知状态机（初始 Idle）。</summary>
    public IntentPerceptionMachine() {
        _fsm = new Fsm<IntentPerceptionState, IntentPerceptionEvent>(_fsmSortedKeys, _fsmRules, IntentPerceptionState.Idle);
        _fsm.SetStateChangedHandler(OnFsmStateChanged);
    }

    private void OnFsmStateChanged(object? sender, TransitionResult<IntentPerceptionState, IntentPerceptionEvent> e) => FsmDispatchEvent(e);

    /// <summary>当前状态。</summary>
    public IntentPerceptionState State => _fsm.CurrentState;
    /// <summary>是否满足行为前置条件（只有 Ready 才允许开始行为）。</summary>
    public bool CanAct => State == IntentPerceptionState.Ready;
    /// <summary>LLM 填写的意图摘要。</summary>
    public string IntentSummary => _ctx.IntentSummary;
    /// <summary>LLM 判定是否相关。</summary>
    public bool Relevant => _ctx.Relevant;
    /// <summary>LLM 判定前置条件是否满足。</summary>
    public bool PreconditionMet => _ctx.PreconditionMet;
    /// <summary>前置条件备注。</summary>
    public string PreconditionNote => _ctx.PreconditionNote;
    /// <summary>清理备注。</summary>
    public string CleanupNote => _ctx.CleanupNote;
    /// <summary>审核备注。</summary>
    public string ReviewNote => _ctx.ReviewNote;
    /// <summary>行为备注（未观察到行为等）。</summary>
    public string ActionNote => _ctx.ActionNote;
    /// <summary>行为是否成功。</summary>
    public bool ActionSucceeded => _ctx.ActionSucceeded;

    /// <summary>向 LLM 暴露填写要求（Idle→AwaitingReport）。</summary>
    public bool RequestReport() {
        if (State == IntentPerceptionState.Idle)
            return _fsm.TryTrigger(IntentPerceptionEvent.ReportRequested, _ctx);
        return State == IntentPerceptionState.AwaitingReport;
    }

    /// <summary>
    /// 接收 LLM 填写的语义报告：不相关→Skipped；相关+前置满足→Ready；相关+前置不满足→Blocked。
    /// 非等待态/已跳过/已忽略/行为已开始后返回 false（迟到报告不改写历史行为）。
    /// </summary>
    public bool ApplyModelReport(LlmIntentPerceptionReport report) {
        ArgumentNullException.ThrowIfNull(report);
        _ctx.Relevant = report.Relevant;
        _ctx.PreconditionMet = report.PreconditionMet;
        _ctx.IntentSummary = report.Intent.Trim();
        _ctx.PreconditionNote = report.Note.Trim();
        if (State == IntentPerceptionState.Idle)
            RequestReport();
        if (State == IntentPerceptionState.AwaitingReport) {
            if (!report.Relevant)
                return _fsm.TryTrigger(IntentPerceptionEvent.IntentIrrelevant, _ctx);
            _fsm.Trigger(IntentPerceptionEvent.IntentSeen, _ctx);
        } else if (State == IntentPerceptionState.Blocked) {
            if (!report.Relevant)
                return _fsm.TryTrigger(IntentPerceptionEvent.IntentIrrelevant, _ctx);
            _fsm.Trigger(IntentPerceptionEvent.RecheckPreconditions, _ctx);
        } else {
            return false;
        }
        return _fsm.TryTrigger(report.PreconditionMet ? IntentPerceptionEvent.PreconditionsMet : IntentPerceptionEvent.PreconditionsBlocked, _ctx);
    }

    /// <summary>本轮结束仍无 LLM 填写时记 Ignored（不伪造完成）。</summary>
    public bool MarkUnreported() => _fsm.TryTrigger(IntentPerceptionEvent.ReportIgnored, _ctx);

    /// <summary>观察意图并进入前置条件检查（兼容旧调用：Idle 时先暴露填写要求）。</summary>
    public void ObserveIntent() {
        if (State == IntentPerceptionState.Idle)
            RequestReport();
        if (State == IntentPerceptionState.Blocked)
            _fsm.Trigger(IntentPerceptionEvent.RecheckPreconditions, _ctx);
        if (State == IntentPerceptionState.AwaitingReport)
            _fsm.Trigger(IntentPerceptionEvent.IntentSeen, _ctx);
    }

    /// <summary>记录前置条件检查结果：满足进入 Ready，不满足进入 Blocked。</summary>
    public bool CompletePreconditions(bool met, string note) {
        _ctx.PreconditionMet = met;
        _ctx.PreconditionNote = note;
        if (State == IntentPerceptionState.Idle || State == IntentPerceptionState.Blocked)
            ObserveIntent();
        if (State == IntentPerceptionState.AwaitingReport)
            ObserveIntent();
        return _fsm.TryTrigger(met ? IntentPerceptionEvent.PreconditionsMet : IntentPerceptionEvent.PreconditionsBlocked, _ctx);
    }

    /// <summary>开始行为 — 仅当状态为 Ready 时允许，否则返回 false（行为必须有条件）。</summary>
    public bool StartAction() => _fsm.TryTrigger(IntentPerceptionEvent.ActionStarted, _ctx);

    /// <summary>结束行为并进入清理阶段（清理不可跳过）。</summary>
    public bool FinishAction(bool succeeded) {
        _ctx.ActionSucceeded = succeeded;
        return _fsm.TryTrigger(IntentPerceptionEvent.ActionFinished, _ctx);
    }

    /// <summary>报告就绪但收尾仍未观察到真实行为 — 诚实记为 Ignored，禁止伪造 Acting。</summary>
    public bool AbandonUnobservedAction() {
        _ctx.ActionNote = "action-not-observed";
        return _fsm.TryTrigger(IntentPerceptionEvent.ActionNotObserved, _ctx);
    }

    /// <summary>完成清理并进入审核阶段。</summary>
    public bool FinishCleanup(string note) {
        _ctx.CleanupNote = note;
        return _fsm.TryTrigger(IntentPerceptionEvent.CleanupFinished, _ctx);
    }

    /// <summary>完成审核并进入终态。</summary>
    public bool FinishReview(bool passed, string note) {
        _ctx.ReviewNote = note;
        return _fsm.TryTrigger(passed ? IntentPerceptionEvent.ReviewPassed : IntentPerceptionEvent.ReviewFailed, _ctx);
    }
}

/// <summary>操作系统感知状态。</summary>
public enum OsPerceptionState {
    /// <summary>尚未开始。</summary>
    Pending,
    /// <summary>正在探测 Python。</summary>
    ProbingPython,
    /// <summary>正在探测 PowerShell。</summary>
    ProbingPowerShell,
    /// <summary>探测完成。</summary>
    Ready,
    /// <summary>探测异常降级。</summary>
    Degraded,
}

/// <summary>操作系统感知事件。</summary>
public enum OsPerceptionEvent {
    /// <summary>开始。</summary>
    Begin,
    /// <summary>Python 已探测。</summary>
    PythonProbed,
    /// <summary>PowerShell 已探测。</summary>
    PowerShellProbed,
    /// <summary>探测失败。</summary>
    Failed,
}

/// <summary>OS 感知上下文。</summary>
public sealed class OsPerceptionContext : FsmContext {
    /// <summary>Python 版本。</summary>
    public string PythonVersion { get; set; } = string.Empty;
    /// <summary>PowerShell 版本。</summary>
    public string PowerShellVersion { get; set; } = string.Empty;
    /// <summary>失败原因。</summary>
    public string Error { get; set; } = string.Empty;
}

/// <summary>操作系统感知状态机 — Python / PowerShell 版本按固定顺序探测。</summary>
[FsmStateMachine(typeof(OsPerceptionState), typeof(OsPerceptionEvent), OsPerceptionState.Pending)]
[Transition(OsPerceptionState.Pending, OsPerceptionEvent.Begin, OsPerceptionState.ProbingPython)]
[Transition(OsPerceptionState.ProbingPython, OsPerceptionEvent.PythonProbed, OsPerceptionState.ProbingPowerShell)]
[Transition(OsPerceptionState.ProbingPython, OsPerceptionEvent.Failed, OsPerceptionState.Degraded)]
[Transition(OsPerceptionState.ProbingPowerShell, OsPerceptionEvent.PowerShellProbed, OsPerceptionState.Ready)]
[Transition(OsPerceptionState.ProbingPowerShell, OsPerceptionEvent.Failed, OsPerceptionState.Degraded)]
public sealed partial class OsPerceptionMachine {
    private readonly OsPerceptionContext _ctx = new();
    private readonly Fsm<OsPerceptionState, OsPerceptionEvent> _fsm;

    /// <summary>创建 OS 感知状态机。</summary>
    public OsPerceptionMachine() {
        _fsm = new Fsm<OsPerceptionState, OsPerceptionEvent>(_fsmSortedKeys, _fsmRules, OsPerceptionState.Pending);
        _fsm.SetStateChangedHandler(OnFsmStateChanged);
    }

    private void OnFsmStateChanged(object? sender, TransitionResult<OsPerceptionState, OsPerceptionEvent> e) => FsmDispatchEvent(e);

    /// <summary>当前状态。</summary>
    public OsPerceptionState State => _fsm.CurrentState;
    /// <summary>降级原因。</summary>
    public string Error => _ctx.Error;

    /// <summary>执行 OS 感知步骤。</summary>
    public void Run(string pythonVersion, string powerShellVersion, string? error = null) {
        _fsm.Trigger(OsPerceptionEvent.Begin, _ctx);
        if (error is not null) {
            _ctx.Error = error;
            _fsm.Trigger(OsPerceptionEvent.Failed, _ctx);
            return;
        }
        _ctx.PythonVersion = pythonVersion;
        _fsm.Trigger(OsPerceptionEvent.PythonProbed, _ctx);
        _ctx.PowerShellVersion = powerShellVersion;
        _fsm.Trigger(OsPerceptionEvent.PowerShellProbed, _ctx);
    }
}

/// <summary>项目感知状态。</summary>
public enum ProjectPerceptionState {
    /// <summary>尚未开始。</summary>
    Pending,
    /// <summary>识别编程/文书类型。</summary>
    DetectingKind,
    /// <summary>识别编程语言。</summary>
    DetectingLanguage,
    /// <summary>检查工具链是否齐全。</summary>
    CheckingToolchain,
    /// <summary>读取最近 Git 历史。</summary>
    ReadingHistory,
    /// <summary>读取文档规范。</summary>
    ReadingDocs,
    /// <summary>完成。</summary>
    Ready,
    /// <summary>失败降级。</summary>
    Degraded,
}

/// <summary>项目感知事件。</summary>
public enum ProjectPerceptionEvent {
    /// <summary>开始。</summary>
    Begin,
    /// <summary>类型已识别。</summary>
    KindDetected,
    /// <summary>语言已识别。</summary>
    LanguageDetected,
    /// <summary>工具链已检查。</summary>
    ToolchainChecked,
    /// <summary>历史已读取。</summary>
    HistoryRead,
    /// <summary>文档规范已读取。</summary>
    DocsRead,
    /// <summary>失败。</summary>
    Failed,
}

/// <summary>项目感知上下文。</summary>
public sealed class ProjectPerceptionContext : FsmContext {
    /// <summary>失败原因。</summary>
    public string Error { get; set; } = string.Empty;
}

/// <summary>项目感知状态机 — 类型→语言→工具链→Git 历史→文档规范，顺序固定且每步可降级。</summary>
[FsmStateMachine(typeof(ProjectPerceptionState), typeof(ProjectPerceptionEvent), ProjectPerceptionState.Pending)]
[Transition(ProjectPerceptionState.Pending, ProjectPerceptionEvent.Begin, ProjectPerceptionState.DetectingKind)]
[Transition(ProjectPerceptionState.DetectingKind, ProjectPerceptionEvent.KindDetected, ProjectPerceptionState.DetectingLanguage)]
[Transition(ProjectPerceptionState.DetectingKind, ProjectPerceptionEvent.Failed, ProjectPerceptionState.Degraded)]
[Transition(ProjectPerceptionState.DetectingLanguage, ProjectPerceptionEvent.LanguageDetected, ProjectPerceptionState.CheckingToolchain)]
[Transition(ProjectPerceptionState.DetectingLanguage, ProjectPerceptionEvent.Failed, ProjectPerceptionState.Degraded)]
[Transition(ProjectPerceptionState.CheckingToolchain, ProjectPerceptionEvent.ToolchainChecked, ProjectPerceptionState.ReadingHistory)]
[Transition(ProjectPerceptionState.CheckingToolchain, ProjectPerceptionEvent.Failed, ProjectPerceptionState.Degraded)]
[Transition(ProjectPerceptionState.ReadingHistory, ProjectPerceptionEvent.HistoryRead, ProjectPerceptionState.ReadingDocs)]
[Transition(ProjectPerceptionState.ReadingHistory, ProjectPerceptionEvent.Failed, ProjectPerceptionState.Degraded)]
[Transition(ProjectPerceptionState.ReadingDocs, ProjectPerceptionEvent.DocsRead, ProjectPerceptionState.Ready)]
[Transition(ProjectPerceptionState.ReadingDocs, ProjectPerceptionEvent.Failed, ProjectPerceptionState.Degraded)]
public sealed partial class ProjectPerceptionMachine {
    private readonly ProjectPerceptionContext _ctx = new();
    private readonly Fsm<ProjectPerceptionState, ProjectPerceptionEvent> _fsm;

    /// <summary>创建项目感知状态机。</summary>
    public ProjectPerceptionMachine() {
        _fsm = new Fsm<ProjectPerceptionState, ProjectPerceptionEvent>(_fsmSortedKeys, _fsmRules, ProjectPerceptionState.Pending);
        _fsm.SetStateChangedHandler(OnFsmStateChanged);
    }

    private void OnFsmStateChanged(object? sender, TransitionResult<ProjectPerceptionState, ProjectPerceptionEvent> e) => FsmDispatchEvent(e);

    /// <summary>当前状态。</summary>
    public ProjectPerceptionState State => _fsm.CurrentState;
    /// <summary>降级原因。</summary>
    public string Error => _ctx.Error;

    /// <summary>推进到类型识别。</summary>
    public void Begin() => _fsm.Trigger(ProjectPerceptionEvent.Begin, _ctx);
    /// <summary>记录类型识别完成。</summary>
    public void KindDetected() => _fsm.Trigger(ProjectPerceptionEvent.KindDetected, _ctx);
    /// <summary>记录语言识别完成。</summary>
    public void LanguageDetected() => _fsm.Trigger(ProjectPerceptionEvent.LanguageDetected, _ctx);
    /// <summary>记录工具链检查完成。</summary>
    public void ToolchainChecked() => _fsm.Trigger(ProjectPerceptionEvent.ToolchainChecked, _ctx);
    /// <summary>记录 Git 历史读取完成。</summary>
    public void HistoryRead() => _fsm.Trigger(ProjectPerceptionEvent.HistoryRead, _ctx);
    /// <summary>记录文档规范读取完成。</summary>
    public void DocsRead() => _fsm.Trigger(ProjectPerceptionEvent.DocsRead, _ctx);
    /// <summary>标记失败降级。</summary>
    public void Fail(string error) {
        _ctx.Error = error;
        _fsm.Trigger(ProjectPerceptionEvent.Failed, _ctx);
    }
}

/// <summary>Git 感知状态。</summary>
public enum GitPerceptionState {
    /// <summary>尚未开始。</summary>
    Pending,
    /// <summary>探测版本。</summary>
    ProbingVersion,
    /// <summary>探测仓库与分支。</summary>
    ProbingRepository,
    /// <summary>完成。</summary>
    Ready,
    /// <summary>降级。</summary>
    Degraded,
}

/// <summary>Git 感知事件。</summary>
public enum GitPerceptionEvent {
    /// <summary>开始。</summary>
    Begin,
    /// <summary>版本已探测。</summary>
    VersionProbed,
    /// <summary>仓库已探测。</summary>
    RepositoryProbed,
    /// <summary>完成。</summary>
    Completed,
    /// <summary>失败。</summary>
    Failed,
}

/// <summary>Git 感知上下文。</summary>
public sealed class GitPerceptionContext : FsmContext {
    /// <summary>失败原因。</summary>
    public string Error { get; set; } = string.Empty;
}

/// <summary>Git 感知状态机 — 版本与仓库信息分开探测，缺失 Git 也是显式事实。</summary>
[FsmStateMachine(typeof(GitPerceptionState), typeof(GitPerceptionEvent), GitPerceptionState.Pending)]
[Transition(GitPerceptionState.Pending, GitPerceptionEvent.Begin, GitPerceptionState.ProbingVersion)]
[Transition(GitPerceptionState.ProbingVersion, GitPerceptionEvent.VersionProbed, GitPerceptionState.ProbingRepository)]
[Transition(GitPerceptionState.ProbingVersion, GitPerceptionEvent.Failed, GitPerceptionState.Degraded)]
[Transition(GitPerceptionState.ProbingRepository, GitPerceptionEvent.RepositoryProbed, GitPerceptionState.Ready)]
[Transition(GitPerceptionState.ProbingRepository, GitPerceptionEvent.Failed, GitPerceptionState.Degraded)]
[Transition(GitPerceptionState.Ready, GitPerceptionEvent.Completed, GitPerceptionState.Ready)]
public sealed partial class GitPerceptionMachine {
    private readonly GitPerceptionContext _ctx = new();
    private readonly Fsm<GitPerceptionState, GitPerceptionEvent> _fsm;

    /// <summary>创建 Git 感知状态机。</summary>
    public GitPerceptionMachine() {
        _fsm = new Fsm<GitPerceptionState, GitPerceptionEvent>(_fsmSortedKeys, _fsmRules, GitPerceptionState.Pending);
        _fsm.SetStateChangedHandler(OnFsmStateChanged);
    }

    private void OnFsmStateChanged(object? sender, TransitionResult<GitPerceptionState, GitPerceptionEvent> e) => FsmDispatchEvent(e);

    /// <summary>当前状态。</summary>
    public GitPerceptionState State => _fsm.CurrentState;
    /// <summary>降级原因。</summary>
    public string Error => _ctx.Error;

    /// <summary>执行 Git 感知步骤。</summary>
    public void Run(bool versionProbed, bool repositoryProbed, string? error = null) {
        _fsm.Trigger(GitPerceptionEvent.Begin, _ctx);
        if (error is not null) {
            _ctx.Error = error;
            _fsm.Trigger(GitPerceptionEvent.Failed, _ctx);
            return;
        }
        if (versionProbed) _fsm.Trigger(GitPerceptionEvent.VersionProbed, _ctx);
        if (repositoryProbed) _fsm.Trigger(GitPerceptionEvent.RepositoryProbed, _ctx);
    }
}