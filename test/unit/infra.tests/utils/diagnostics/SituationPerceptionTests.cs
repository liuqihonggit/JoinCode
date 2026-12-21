namespace Infra.Utils.Tests;

/// <summary>显式流程感知状态机与探测器（DSG075 / ADR 0237）。</summary>
public sealed class SituationPerceptionTests {
    private sealed class StubProcessService : IProcessService {
        private readonly Func<ProcessOptions, ProcessResult> _handler;
        public StubProcessService(Func<ProcessOptions, ProcessResult> handler) => _handler = handler;
        public Task<ProcessResult> ExecuteAsync(ProcessOptions options, CancellationToken ct = default) =>
            Task.FromResult(_handler(options));
        public Task<IInteractiveProcess> StartInteractiveAsync(InteractiveProcessOptions options, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<bool> OpenAsync(string path, CancellationToken ct = default) => Task.FromResult(false);
        public Task<string?> FindExecutableAsync(string name, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public bool IsProcessRunning(string processName) => false;
    }

    private static ProcessResult Ok(string stdout) =>
        new() { ExitCode = 0, StandardOutput = stdout, StandardError = string.Empty, ExecutionTime = TimeSpan.Zero };

    private static SituationHost Host(string host, string cwd) => new() {
        MachineName = host,
        OsDescription = "Windows",
        Architecture = "X64",
        UserName = "tester",
        WorkingDirectory = cwd,
    };

    [Fact]
    public void IntentMachine_RequiresLlmReport_ThenEnforcesPreconditions_Cleanup_And_Review() {
        var machine = new IntentPerceptionMachine();
        machine.RequestReport().Should().BeTrue();
        machine.State.Should().Be(IntentPerceptionState.AwaitingReport);
        machine.StartAction().Should().BeFalse("LLM 未填写前禁止行为");

        machine.ApplyModelReport(new LlmIntentPerceptionReport(true, false, "检查环境", "缺少 Python")).Should().BeTrue();
        machine.State.Should().Be(IntentPerceptionState.Blocked);
        machine.CanAct.Should().BeFalse();

        machine.ApplyModelReport(new LlmIntentPerceptionReport(true, true, "检查环境", "全部就绪")).Should().BeTrue();
        machine.State.Should().Be(IntentPerceptionState.Ready);
        machine.StartAction().Should().BeTrue();
        machine.FinishAction(succeeded: true).Should().BeTrue();
        machine.State.Should().Be(IntentPerceptionState.CleaningUp, "行为结束后必须先清理");
        machine.FinishCleanup("released").Should().BeTrue();
        machine.State.Should().Be(IntentPerceptionState.Reviewing, "清理后必须审核");
        machine.FinishReview(passed: true, "ok").Should().BeTrue();
        machine.State.Should().Be(IntentPerceptionState.Completed);
        machine.CleanupNote.Should().Be("released");
        machine.ReviewNote.Should().Be("ok");
        machine.IntentSummary.Should().Be("检查环境");
    }

    [Fact]
    public async Task Probe_DetectsProgrammingProject_Toolchain_GitHistory_AndDocs() {
        var fs = new IO.FileSystem.InMemoryFileSystem();
        var cwd = Path.Combine(Path.GetTempPath(), "situation-" + Guid.NewGuid().ToString("N"));
        fs.CreateDirectory(cwd);
        fs.CreateDirectory(Path.Combine(cwd, ".git"));
        fs.CreateDirectory(Path.Combine(cwd, "docs"));
        await fs.WriteAllText(Path.Combine(cwd, "package.json"), "{}");
        await fs.WriteAllText(Path.Combine(cwd, "index.ts"), "export const x = 1;");
        await fs.WriteAllText(Path.Combine(cwd, "README.md"), "# demo");
        await fs.WriteAllText(Path.Combine(cwd, "AGENTS.md"), "# rules");

        var log = string.Join("\n", Enumerable.Range(1, 10).Select(i => $"{i:x7} commit subject {i}"));
        var process = new StubProcessService(options => {
            var args = options.ArgumentList is null ? string.Empty : string.Join(' ', options.ArgumentList);
            return options.FileName.ToLowerInvariant() switch {
                "python" => Ok("Python 3.12.4"),
                "python3" => Ok("Python 3.12.4"),
                "pwsh" => throw new InvalidOperationException("pwsh missing"),
                "powershell" => Ok("5.1.22621.1"),
                "git" when args.Contains("--version", StringComparison.Ordinal) => Ok("git version 2.55.0.windows.1"),
                "git" when args.Contains("log", StringComparison.Ordinal) => Ok(log),
                "git" when args.Contains("rev-parse", StringComparison.Ordinal) => Ok("w1"),
                _ => throw new InvalidOperationException("missing " + options.FileName),
            };
        });
        var probe = new Infrastructure.Diagnostics.SituationProbe(fs, process, clock: () => DateTimeOffset.Parse("2026-12-21T00:00:00Z"));
        Infrastructure.Diagnostics.SituationProbe.ClearCache();

        var result = await probe.CollectAsync(cwd, previous: null);

        result.CollectionError.Should().BeEmpty();
        result.Snapshot.ProjectKind.Should().Be(SituationProjectKind.Programming);
        result.Snapshot.Languages.Should().Contain("JavaScript/TypeScript");
        result.Snapshot.RequiredTools.Should().Contain("node");
        result.Snapshot.MissingTools.Should().Contain("node", "node 未安装时环境不齐全");
        result.Snapshot.ToolchainReady.Should().BeFalse();
        result.Snapshot.PythonPresent.Should().BeTrue();
        result.Snapshot.PythonVersion.Should().Be("3.12.4");
        result.Snapshot.PowerShellPresent.Should().BeTrue();
        result.Snapshot.PowerShellVersion.Should().Be("5.1.22621.1");
        result.Snapshot.GitPresent.Should().BeTrue();
        result.Snapshot.GitVersion.Should().Be("2.55.0");
        result.Snapshot.IsGitRepo.Should().BeTrue();
        result.Snapshot.GitBranch.Should().Be("w1");
        result.Snapshot.RecentCommits.Should().HaveCount(10, "最近 10 条 Git 历史必须全部保留");
        result.Snapshot.DocConventions.Should().Contain("AGENTS.md").And.Contain("README.md").And.Contain("docs");
        result.Switch.HasPrevious.Should().BeFalse();

        var session = Infrastructure.Diagnostics.SituationSession.FromProbeResult(result);
        session.OsState.Should().Be(OsPerceptionState.Ready);
        session.ProjectState.Should().Be(ProjectPerceptionState.Ready);
        session.GitState.Should().Be(GitPerceptionState.Ready);
        session.EnvironmentState.Should().Be(SessionEnvironmentState.FirstSeen);
        session.Intent.State.Should().Be(IntentPerceptionState.AwaitingReport, "机器探测完成只暴露 LLM 填写要求");
        session.ApplyModelIntentReport(new LlmIntentPerceptionReport(true, true, "检查项目", "机器事实已读取")).Should().BeTrue();
        session.Intent.State.Should().Be(IntentPerceptionState.Ready);
    }

    [Fact]
    public async Task Probe_DetectsDocumentProject_WithoutRequiringCodeToolchain() {
        var fs = new IO.FileSystem.InMemoryFileSystem();
        var cwd = Path.Combine(Path.GetTempPath(), "situation-doc-" + Guid.NewGuid().ToString("N"));
        fs.CreateDirectory(cwd);
        await fs.WriteAllText(Path.Combine(cwd, "README.md"), "# 文书项目");
        await fs.WriteAllText(Path.Combine(cwd, "方案.md"), "# 方案");

        var process = new StubProcessService(_ => throw new InvalidOperationException("no tools"));
        var probe = new Infrastructure.Diagnostics.SituationProbe(fs, process, clock: () => DateTimeOffset.Parse("2026-12-21T00:00:00Z"));
        Infrastructure.Diagnostics.SituationProbe.ClearCache();

        var result = await probe.CollectAsync(cwd, previous: null);

        result.Snapshot.ProjectKind.Should().Be(SituationProjectKind.Document);
        result.Snapshot.Languages.Should().BeEmpty();
        result.Snapshot.RequiredTools.Should().BeEmpty();
        result.Snapshot.ToolchainReady.Should().BeTrue("文书项目不要求编程工具链");
        result.Snapshot.HasDocumentation.Should().BeTrue();
        result.Snapshot.DocConventions.Should().Contain("README.md");
        result.Snapshot.IsGitRepo.Should().BeFalse();
        var session = Infrastructure.Diagnostics.SituationSession.FromProbeResult(result);
        session.ProjectState.Should().Be(ProjectPerceptionState.Ready);
        session.GitState.Should().Be(GitPerceptionState.Ready);
        session.EnvironmentState.Should().Be(SessionEnvironmentState.FirstSeen);
    }

    [Fact]
    public void Session_WithChangedAnchor_IsSwitched_And_ReviewNeedsAlertDelivery() {
        var currentHost = Host("NEW-PC", "/work/repo");
        var snapshot = new Infrastructure.Diagnostics.SituationSnapshot {
            Host = currentHost,
            PythonPresent = true, PythonVersion = "3.12.4",
            PowerShellPresent = true, PowerShellVersion = "7.6.4",
            GitPresent = true, GitVersion = "2.55.0",
            ProjectKind = SituationProjectKind.Programming,
            Languages = ["C#"], RequiredTools = ["dotnet"], ToolchainReady = true,
            IsGitRepo = true, GitBranch = "w1",
            DocConventions = ["AGENTS.md"],
        };
        var current = Infrastructure.Diagnostics.SituationAnchor.From(snapshot);
        var previous = new Infrastructure.Diagnostics.SituationAnchor {
            Host = "OLD-PC|Windows|X64|tester",
            WorkingDirectory = "/work/repo",
            Signature = "py=3.11.9;pwsh=7.6.4;git=2.55.0;project=programming:C#;branch=w1",
        };
        var sw = Infrastructure.Diagnostics.SituationProbe.CompareAnchors(previous, current);
        sw.HasChanges.Should().BeTrue();
        sw.HostChanged.Should().BeTrue();
        sw.ToolchainChanged.Should().BeTrue();
        sw.ChangedAspects.Should().Contain("host").And.Contain("toolchain");

        var session = Infrastructure.Diagnostics.SituationSession.FromProbeResult(new Infrastructure.Diagnostics.SituationProbeResult {
            Snapshot = snapshot, Switch = sw, Anchor = current,
        });
        session.EnvironmentState.Should().Be(SessionEnvironmentState.Switched);
        session.Intent.State.Should().Be(IntentPerceptionState.AwaitingReport);
        session.TryStartAction().Should().BeFalse("未经 LLM 填写不得开始行为");
        session.ApplyModelIntentReport(new LlmIntentPerceptionReport(true, true, "继续任务", "已收到切换提醒")).Should().BeTrue();
        session.TryStartAction().Should().BeTrue();
        session.FinalizeAtEnd(switchAlertDelivered: false).Should().Be(IntentPerceptionState.Failed, "切换提醒未送达时审核不通过");
    }
}