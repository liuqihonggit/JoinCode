namespace Infrastructure.Diagnostics;

/// <summary>当前执行主机的身份快照 — 用于判断同一会话是否切换了电脑/系统/用户。</summary>
public sealed record SituationHost {
    /// <summary>机器名。</summary>
    public required string MachineName { get; init; }
    /// <summary>操作系统描述。</summary>
    public required string OsDescription { get; init; }
    /// <summary>进程架构。</summary>
    public required string Architecture { get; init; }
    /// <summary>当前用户名。</summary>
    public required string UserName { get; init; }
    /// <summary>当前工作目录绝对路径。</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>主机标识（机器名|系统|架构|用户），跨电脑比较的主键。</summary>
    public string HostKey => $"{MachineName}|{OsDescription}|{Architecture}|{UserName}";

    /// <summary>捕获当前主机身份；任何字段异常都退回可读占位，不抛出。</summary>
    public static SituationHost Capture(string? workingDirectory = null) {
        var cwd = string.IsNullOrWhiteSpace(workingDirectory) ? Environment.CurrentDirectory : workingDirectory;
        try {
            cwd = Path.GetFullPath(cwd);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[SITUATION] cwd normalize failed: {ex.GetType().Name}: {ex.Message}");
        }
        return new SituationHost {
            MachineName = Safe(static () => Environment.MachineName, "unknown-host"),
            OsDescription = Safe(static () => RuntimeInformation.OSDescription, "unknown-os"),
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            UserName = Safe(static () => Environment.UserName, "unknown-user"),
            WorkingDirectory = cwd,
        };
    }

    private static string Safe(Func<string> read, string fallback) {
        try {
            var value = read();
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[SITUATION] host field failed: {ex.GetType().Name}: {ex.Message}");
            return fallback;
        }
    }
}

/// <summary>项目类型 — 编程 / 文书 / 未知。</summary>
public enum SituationProjectKind {
    /// <summary>未识别到项目标记。</summary>
    Unknown,
    /// <summary>编程项目（代码/工程标记优先）。</summary>
    Programming,
    /// <summary>文书项目（无编程标记，仅文档类文件）。</summary>
    Document,
}

/// <summary>一条 Git 提交摘要。</summary>
/// <param name="Hash">短哈希。</param>
/// <param name="Subject">提交主题。</param>
public sealed record SituationCommit(string Hash, string Subject) {
    /// <summary>格式化为 <c>hash subject</c>，超长主题截断到 80 字符。</summary>
    public string Format() {
        var subject = Subject.Length <= 80 ? Subject : Subject[..80] + "…";
        return $"{Hash} {subject}";
    }
}

/// <summary>一次感知探测得到的客观事实集合。</summary>
public sealed record SituationSnapshot {
    /// <summary>当前主机。</summary>
    public required SituationHost Host { get; init; }
    /// <summary>Python 是否可用（python/python3 任一）。</summary>
    public bool PythonPresent { get; init; }
    /// <summary>Python 版本。</summary>
    public string PythonVersion { get; init; } = string.Empty;
    /// <summary>PowerShell 是否可用（pwsh 或 Windows PowerShell）。</summary>
    public bool PowerShellPresent { get; init; }
    /// <summary>PowerShell 版本。</summary>
    public string PowerShellVersion { get; init; } = string.Empty;
    /// <summary>PowerShell 来源（pwsh / powershell）。</summary>
    public string PowerShellDetail { get; init; } = string.Empty;
    /// <summary>Git 是否可用。</summary>
    public bool GitPresent { get; init; }
    /// <summary>Git 版本。</summary>
    public string GitVersion { get; init; } = string.Empty;
    /// <summary>项目类型。</summary>
    public SituationProjectKind ProjectKind { get; init; }
    /// <summary>识别到的编程语言（按固定顺序）。</summary>
    public IReadOnlyList<string> Languages { get; init; } = [];
    /// <summary>语言对应的必需工具。</summary>
    public IReadOnlyList<string> RequiredTools { get; init; } = [];
    /// <summary>缺失的必需工具。</summary>
    public IReadOnlyList<string> MissingTools { get; init; } = [];
    /// <summary>必需工具链是否齐全（文书项目视为齐全）。</summary>
    public bool ToolchainReady { get; init; }
    /// <summary>是否检测到文档类文件。</summary>
    public bool HasDocumentation { get; init; }
    /// <summary>是否处于 Git 仓库内。</summary>
    public bool IsGitRepo { get; init; }
    /// <summary>Git 仓库根目录。</summary>
    public string GitRoot { get; init; } = string.Empty;
    /// <summary>当前分支（detached 时为空或 detached）。</summary>
    public string GitBranch { get; init; } = string.Empty;
    /// <summary>最近 10 条提交。</summary>
    public IReadOnlyList<SituationCommit> RecentCommits { get; init; } = [];
    /// <summary>检测到的文档规范/约定文件。</summary>
    public IReadOnlyList<string> DocConventions { get; init; } = [];
    /// <summary>降级原因（探测异常/超时），不影响其余事实。</summary>
    public IReadOnlyList<string> DegradedReasons { get; init; } = [];

    /// <summary>构建用于跨电脑比较的签名（工具版本 + 项目 + 分支）。</summary>
    public string BuildSignature() =>
        $"py={(PythonPresent ? PythonVersion : "missing")};pwsh={(PowerShellPresent ? PowerShellVersion : "missing")};git={(GitPresent ? GitVersion : "missing")};project={ProjectKind.ToString().ToLowerInvariant()}:{string.Join(',', Languages)};branch={(IsGitRepo ? GitBranch : "none")}";
}

/// <summary>会话持久化的环境锚点 — 上次看到该会话时所在电脑/目录/签名。</summary>
public sealed record SituationAnchor {
    /// <summary>主机标识。</summary>
    public string Host { get; init; } = string.Empty;
    /// <summary>工作目录。</summary>
    public string WorkingDirectory { get; init; } = string.Empty;
    /// <summary>环境签名。</summary>
    public string Signature { get; init; } = string.Empty;

    /// <summary>是否为空锚点（旧会话/首次运行）。</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Host) && string.IsNullOrEmpty(WorkingDirectory) && string.IsNullOrEmpty(Signature);

    /// <summary>由主机与快照生成锚点。</summary>
    public static SituationAnchor From(SituationSnapshot snapshot) => new() {
        Host = snapshot.Host.HostKey,
        WorkingDirectory = snapshot.Host.WorkingDirectory,
        Signature = snapshot.BuildSignature(),
    };
}

/// <summary>会话环境比较结果（对应 SessionEnvironmentMachine 的 FirstSeen/Stable/Switched）。</summary>
public sealed record SituationSwitch {
    /// <summary>是否存在上一锚点。</summary>
    public bool HasPrevious { get; init; }
    /// <summary>主机是否变化（跨电脑）。</summary>
    public bool HostChanged { get; init; }
    /// <summary>工作目录是否变化。</summary>
    public bool DirectoryChanged { get; init; }
    /// <summary>签名是否变化。</summary>
    public bool SignatureChanged { get; init; }
    /// <summary>工具链版本是否变化。</summary>
    public bool ToolchainChanged { get; init; }
    /// <summary>项目类型/语言/分支是否变化。</summary>
    public bool ProjectChanged { get; init; }
    /// <summary>发生变化的维度列表（host/cwd/toolchain/project）。</summary>
    public IReadOnlyList<string> ChangedAspects { get; init; } = [];
    /// <summary>上一锚点。</summary>
    public SituationAnchor Previous { get; init; } = new();
    /// <summary>当前锚点。</summary>
    public SituationAnchor Current { get; init; } = new();

    /// <summary>是否存在任何变化。</summary>
    public bool HasChanges => HasPrevious && ChangedAspects.Count > 0;
}

/// <summary>会话环境状态 — 首次、稳定、已切换。</summary>
public enum SessionEnvironmentState {
    /// <summary>尚未开始比较。</summary>
    Empty,
    /// <summary>正在比较上一锚点。</summary>
    Observing,
    /// <summary>首次记录，无上一锚点。</summary>
    FirstSeen,
    /// <summary>与上一锚点一致。</summary>
    Stable,
    /// <summary>检测到主机/目录/工具链/项目变化。</summary>
    Switched,
}

/// <summary>会话环境比较事件。</summary>
public enum SessionEnvironmentEvent {
    /// <summary>开始比较。</summary>
    Begin,
    /// <summary>没有上一锚点。</summary>
    PreviousMissing,
    /// <summary>与上一锚点一致。</summary>
    PreviousMatched,
    /// <summary>与上一锚点不同。</summary>
    PreviousDifferent,
}

/// <summary>会话环境比较状态机上下文。</summary>
public sealed class SessionEnvironmentContext : FsmContext {
    /// <summary>最近一次比较结果。</summary>
    public SituationSwitch Comparison { get; set; } = new();
}

/// <summary>会话环境比较状态机 — Empty → Observing → FirstSeen/Stable/Switched。</summary>
[FsmStateMachine(typeof(SessionEnvironmentState), typeof(SessionEnvironmentEvent), SessionEnvironmentState.Empty)]
[Transition(SessionEnvironmentState.Empty, SessionEnvironmentEvent.Begin, SessionEnvironmentState.Observing)]
[Transition(SessionEnvironmentState.Observing, SessionEnvironmentEvent.PreviousMissing, SessionEnvironmentState.FirstSeen)]
[Transition(SessionEnvironmentState.Observing, SessionEnvironmentEvent.PreviousMatched, SessionEnvironmentState.Stable)]
[Transition(SessionEnvironmentState.Observing, SessionEnvironmentEvent.PreviousDifferent, SessionEnvironmentState.Switched)]
[Transition(SessionEnvironmentState.FirstSeen, SessionEnvironmentEvent.Begin, SessionEnvironmentState.Observing)]
[Transition(SessionEnvironmentState.Stable, SessionEnvironmentEvent.Begin, SessionEnvironmentState.Observing)]
[Transition(SessionEnvironmentState.Switched, SessionEnvironmentEvent.Begin, SessionEnvironmentState.Observing)]
public sealed partial class SessionEnvironmentMachine {
    private readonly SessionEnvironmentContext _ctx = new();
    private readonly Fsm<SessionEnvironmentState, SessionEnvironmentEvent> _fsm;

    /// <summary>创建会话环境比较状态机（初始 Empty）。</summary>
    public SessionEnvironmentMachine() {
        _fsm = new Fsm<SessionEnvironmentState, SessionEnvironmentEvent>(_fsmSortedKeys, _fsmRules, SessionEnvironmentState.Empty);
        _fsm.SetStateChangedHandler(OnFsmStateChanged);
    }

    private void OnFsmStateChanged(object? sender, TransitionResult<SessionEnvironmentState, SessionEnvironmentEvent> e) => FsmDispatchEvent(e);

    /// <summary>当前状态。</summary>
    public SessionEnvironmentState State => _fsm.CurrentState;

    /// <summary>最近一次比较结果。</summary>
    public SituationSwitch Comparison => _ctx.Comparison;

    /// <summary>输入比较结果并推进状态机。</summary>
    public SessionEnvironmentState Evaluate(SituationSwitch comparison) {
        _ctx.Comparison = comparison;
        _fsm.Trigger(SessionEnvironmentEvent.Begin, _ctx);
        var evt = !comparison.HasPrevious
            ? SessionEnvironmentEvent.PreviousMissing
            : comparison.HasChanges ? SessionEnvironmentEvent.PreviousDifferent : SessionEnvironmentEvent.PreviousMatched;
        _fsm.Trigger(evt, _ctx);
        return State;
    }
}