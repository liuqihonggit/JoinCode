namespace Core.Tests.Query.Perception;

/// <summary>系统环境感知源（DSG073）— 0 轮冲突引导、三级节拍与收尾前强制 flush。</summary>
public sealed class EnvironmentPerceptionSourceTests {
    private static Infrastructure.Diagnostics.EnvironmentConflict SampleConflict() => new() {
        Root = "/repo",
        CurrentBranch = "main",
        OtherLabel = "feature/x",
        OtherRef = "feature/x",
        Paths = ["src/shared.cs"],
        Severity = "critical",
        MergeConflict = true,
    };

    private static Infrastructure.Diagnostics.EnvironmentEventLog CreateLog(out IO.FileSystem.InMemoryFileSystem fs, string name) {
        fs = new IO.FileSystem.InMemoryFileSystem();
        var dir = Path.Combine(Path.GetTempPath(), name);
        return new Infrastructure.Diagnostics.EnvironmentEventLog(dir, fs);
    }

    [Fact]
    public async Task FirstCollect_InjectsBootstrapConflictAndUrgentEvents() {
        var log = CreateLog(out _, "env-src-bootstrap");
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var rule = Infrastructure.Diagnostics.RuntimeEventRules.Default.Resolve("git_worktree_overlap");
        rule.Bootstrap.Should().BeTrue();
        var source = new EnvironmentPerceptionSource(log, Infrastructure.Diagnostics.RuntimeEventRules.Default, [SampleConflict()],
            () => now);
        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "stale-1", Kind = "file_stale_write", Key = "a.cs", Summary = "文件被外部修改"
        });

        var snapshot = await source.CollectAsync();

        snapshot.Events.Should().ContainSingle(evt => evt.Severity == PerceptionEventSeverity.MustNotify && evt.Text.Contains("<bootstrap_conflict", StringComparison.Ordinal));
        snapshot.Events.Should().ContainSingle(evt => evt.Severity == PerceptionEventSeverity.MustDeliver && evt.Text.Contains("1-紧急", StringComparison.Ordinal) && evt.Text.Contains("file_stale_write", StringComparison.Ordinal));
        (await source.CollectAsync()).Events.Should().BeEmpty("已消费事件与 0 轮引导不重复注入");
    }

    [Fact]
    public async Task NormalDelivery_WaitsForInterval_OrTodoRound_AndFlushesAtEnd() {
        var log = CreateLog(out _, "env-src-normal");
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var todoGen = 0L;
        var source = new EnvironmentPerceptionSource(log, Infrastructure.Diagnostics.RuntimeEventRules.Default, [],
            () => now, () => todoGen);
        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "ov-1", Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/x", Summary = "分支重叠"
        });

        var first = await source.CollectAsync();
        first.Events.Should().BeEmpty("normal 级未到 10 分钟且无 TODO 轮次");

        now = now.AddSeconds(599);
        (await source.CollectAsync()).Events.Should().BeEmpty();

        todoGen++;
        var byTodo = await source.CollectAsync();
        byTodo.Events.Should().ContainSingle(evt => evt.Severity == PerceptionEventSeverity.MustNotify
            && evt.Text.Contains("2-一般", StringComparison.Ordinal) && evt.Text.Contains("git_worktree_overlap", StringComparison.Ordinal));

        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "ov-2", Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/y", Summary = "另一分支重叠"
        });
        (await source.CollectAsync()).Events.Should().BeEmpty();
        now = now.AddSeconds(600);
        var byInterval = await source.CollectAsync();
        byInterval.Events.Should().ContainSingle(evt => evt.Text.Contains("另一分支重叠", StringComparison.Ordinal));

        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "ov-3", Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/z", Summary = "收尾前待投递"
        });
        (await source.CollectAsync()).Events.Should().BeEmpty();
        source.FlushForEnd();
        var flushed = await new PerceptionSession([source], backgroundAlreadyInjected: false).CollectAsync();
        flushed.Events.Should().ContainSingle(evt => evt.Severity == PerceptionEventSeverity.MustDeliver
            && evt.Text.Contains("收尾前待投递", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TimerDelivery_WaitsForInterval() {
        var timerRulesYaml = """
            version: 3
            categories:
              config: {enabled: true, label: "配置变化"}
              system: {enabled: true, label: "System"}
            delivery:
              timer: {label: "3-定时", triggers: [timer], timer_seconds: 300, flush_on_end: true}
            rules:
              config_changed:
                category: config
                enabled: true
                hint: true
                email: false
                delivery: timer
            """;
        var rules = Infrastructure.Diagnostics.RuntimeEventRules.Parse(timerRulesYaml, "test");
        var log = CreateLog(out _, "env-src-timer");
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var source = new EnvironmentPerceptionSource(log, rules, [], () => now, () => 0L);
        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "cfg-1", Kind = "config_changed", Key = "flags", Summary = "配置已变化"
        });

        (await source.CollectAsync()).Events.Should().BeEmpty();
        now = now.AddSeconds(299);
        (await source.CollectAsync()).Events.Should().BeEmpty();
        now = now.AddSeconds(1);
        var due = await source.CollectAsync();
        due.Events.Should().ContainSingle(evt => evt.Severity == PerceptionEventSeverity.MustNotify
            && evt.Text.Contains("3-定时", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DisabledCategory_SkipsBootstrapAndEvents() {
        var rulesYaml = """
            version: 3
            categories:
              git: {enabled: false, label: "Git"}
              file: {enabled: true, label: "File"}
            delivery:
              urgent: {label: "1-紧急", triggers: [every_step], flush_on_end: true}
              normal: {label: "2-一般", triggers: [round, interval], interval_seconds: 600, flush_on_end: true}
              timer: {label: "3-定时", triggers: [timer], timer_seconds: 300, flush_on_end: true}
            rules:
              git_worktree_overlap:
                category: git
                enabled: true
                hint: true
                email: true
                delivery: normal
                bootstrap: true
              file_stale_write:
                category: file
                enabled: true
                hint: true
                email: false
                delivery: urgent
            """;
        var rules = Infrastructure.Diagnostics.RuntimeEventRules.Parse(rulesYaml, "test");
        var log = CreateLog(out _, "env-src-disabled");
        var source = new EnvironmentPerceptionSource(log, rules, [SampleConflict()],
            () => DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "ov-disabled", Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/x", Summary = "不应出现"
        });
        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "stale-enabled", Kind = "file_stale_write", Key = "a.cs", Summary = "应出现"
        });

        var result = await source.CollectAsync();

        result.Events.Should().ContainSingle(evt => evt.Text.Contains("应出现", StringComparison.Ordinal));
        result.Events.Should().NotContain(evt => evt.Text.Contains("不应出现", StringComparison.Ordinal) || evt.Text.Contains("bootstrap_conflict", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RoundZeroCapture_AndPerStepObserve_AreWiredThroughStateMachine() {
        var log = CreateLog(out _, "env-src-round0-wiring");
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var observes = 0;
        var source = new EnvironmentPerceptionSource(
            log, Infrastructure.Diagnostics.RuntimeEventRules.Default,
            initialConflicts: null, clock: () => now, todoGeneration: () => 0L,
            workingDirectory: "/fake/repo",
            roundZeroResult: new Infrastructure.Diagnostics.EnvironmentRoundZeroResult { Conflicts = [SampleConflict()] },
            observe: _ => observes++);

        var first = await source.CollectAsync();

        first.Events.Should().ContainSingle(evt => evt.Severity == PerceptionEventSeverity.MustNotify
            && evt.Text.Contains("<bootstrap_conflict", StringComparison.Ordinal), "0 轮捕获经 round_zero 触发原语投递");
        source.RoundZeroState.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Delivered);
        observes.Should().Be(1);

        (await source.CollectAsync()).Events.Should().BeEmpty();
        observes.Should().Be(2, "每次 ReAct 迭代步首都会做一次轻量快照观测");
    }

    [Fact]
    public async Task RoundZeroFacts_NoActionableRecommendations_ProducesNoPerceptionMessage() {
        var log = CreateLog(out _, "env-src-round0-noop");
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var source = new EnvironmentPerceptionSource(
            log, Infrastructure.Diagnostics.RuntimeEventRules.Default,
            initialConflicts: [], clock: () => now, todoGeneration: () => 0L,
            workingDirectory: "/fake/repo",
            roundZeroResult: new Infrastructure.Diagnostics.EnvironmentRoundZeroResult {
                Facts = [
                    new() { Name = "python", Kind = Infrastructure.Diagnostics.EnvironmentFactKind.Tool, Present = true, Version = "3.12.4", RecommendedForProject = true, RecommendationReason = "通用" },
                    new() { Name = "node", Kind = Infrastructure.Diagnostics.EnvironmentFactKind.Tool, Present = false, InstallCommand = "winget install -e --id OpenJS.NodeJS.LTS" },
                    new() { Name = "AGENTS.md", Kind = Infrastructure.Diagnostics.EnvironmentFactKind.InstructionFile, Present = true },
                ],
            },
            observe: _ => { });

        var first = await source.CollectAsync();

        first.Events.Should().BeEmpty("已安装工具与已加载规则已在首次系统提示词中，没有可执行建议时零注入以节省 token");
        source.RoundZeroState.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Delivered);
    }

    [Fact]
    public async Task RoundZeroProbe_InjectsEnvironmentFactsGuidanceIntoFirstPrompt() {
        var log = CreateLog(out _, "env-src-round0-facts");
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var source = new EnvironmentPerceptionSource(
            log, Infrastructure.Diagnostics.RuntimeEventRules.Default,
            initialConflicts: [], clock: () => now, todoGeneration: () => 0L,
            workingDirectory: "/fake/repo",
            roundZeroResult: new Infrastructure.Diagnostics.EnvironmentRoundZeroResult {
                Facts = [
                    new() { Name = "python", Kind = Infrastructure.Diagnostics.EnvironmentFactKind.Tool, Present = true, Version = "3.12.4", Detail = "python", RecommendedForProject = true, RecommendationReason = "通用" },
                    new() { Name = "powershell", Kind = Infrastructure.Diagnostics.EnvironmentFactKind.Tool, Present = true, Version = "7.4.6", Detail = "pwsh" },
                    new() {
                        Name = "node", Kind = Infrastructure.Diagnostics.EnvironmentFactKind.Tool, Present = false,
                        InstallCommand = "winget install -e --id OpenJS.NodeJS.LTS",
                        RecommendedForProject = true, RecommendationReason = "package.json",
                    },
                    new() { Name = "AGENTS.md", Kind = Infrastructure.Diagnostics.EnvironmentFactKind.InstructionFile, Present = true, Detail = "/fake/repo/AGENTS.md" },
                    new() { Name = "CLAUDE.md", Kind = Infrastructure.Diagnostics.EnvironmentFactKind.InstructionFile, Present = false },
                ],
            },
            observe: _ => { });

        var first = await source.CollectAsync();

        var card = first.Events.Should().ContainSingle(evt => evt.Severity == PerceptionEventSeverity.MustNotify).Subject;
        card.Text.Should().StartWith("<environment_round_zero");
        card.Text.Should().Contain("node(package.json)=未安装[安装: winget install -e --id OpenJS.NodeJS.LTS]");
        card.Text.Should().Contain("勿直接调用缺失工具");
        card.Text.Should().NotContain("python=", "已安装工具版本已在首次系统提示词 EnvironmentSection 中，不重复注入");
        card.Text.Should().NotContain("powershell=");
        card.Text.Should().NotContain("AGENTS.md=", "已加载的项目规则不再重复");
        card.Text.Should().NotContain("CLAUDE.md=");
        source.RoundZeroState.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Delivered);
    }

    [Fact]
    public async Task RoundZeroFacts_InstallModeOff_DoesNotShowInstallHint() {
        var rulesYaml = """
            version: 3
            categories:
              system: {enabled: true, label: "System"}
            delivery:
              normal: {label: "2-一般", triggers: [round_zero], flush_on_end: true}
            rules:
              environment_round_zero: {category: system, enabled: true, hint: true, email: false, delivery: normal, bootstrap: true}
            round_zero:
              install_mode: off
            """;
        var rules = Infrastructure.Diagnostics.RuntimeEventRules.Parse(rulesYaml, "test");
        var log = CreateLog(out _, "env-src-round0-install-off");
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var source = new EnvironmentPerceptionSource(
            log, rules,             initialConflicts: [], clock: () => now, todoGeneration: () => 0L,
            workingDirectory: "/fake/repo",
            roundZeroResult: new Infrastructure.Diagnostics.EnvironmentRoundZeroResult {
                Facts = [new() {
                    Name = "node", Kind = Infrastructure.Diagnostics.EnvironmentFactKind.Tool, Present = false,
                    InstallCommand = "winget install -e --id OpenJS.NodeJS.LTS",
                    RecommendedForProject = true, RecommendationReason = "package.json",
                }],
            },
            observe: _ => { });

        var first = await source.CollectAsync();

        var card = first.Events.Should().ContainSingle().Subject;
        card.Text.Should().Contain("node(package.json)=未安装");
        card.Text.Should().NotContain("[安装:");
        card.Text.Should().NotContain("winget");
    }

    [Fact]
    public async Task ReActObserve_DetectsNewCommitInSameCollect_AndFiresEveryCommitTrigger() {
        var rulesYaml = """
            version: 3
            categories:
              git: {enabled: true, label: "Git"}
            delivery:
              on_commit: {label: "提交触发", triggers: [every_commit], flush_on_end: false}
            rules:
              git_worktree_overlap:
                category: git
                enabled: true
                hint: true
                email: false
                delivery: on_commit
            """;
        var rules = Infrastructure.Diagnostics.RuntimeEventRules.Parse(rulesYaml, "test");
        var log = CreateLog(out _, "env-src-react-commit");
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var observeCalls = 0;
        var source = new EnvironmentPerceptionSource(
            log, rules, initialConflicts: [], clock: () => now, todoGeneration: () => 0L,
            workingDirectory: "/fake/repo",
            observe: _ => {
                observeCalls++;
                log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
                    Id = $"commit-react-{observeCalls}", Kind = "git_commit", Key = "repo", NewValue = "abc123"
                });
            });
        (await source.CollectAsync()).Events.Should().BeEmpty("首轮观测只写 commit 事件，无待投递推荐");

        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "ov-react-1", Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/x", Summary = "ReAct 期间的重叠"
        });
        var delivered = await source.CollectAsync();

        delivered.Events.Should().ContainSingle(evt => evt.Text.Contains("ReAct 期间的重叠", StringComparison.Ordinal),
            "下一步 ReAct 的 Observe 检测到新 commit 后，同一收集步内触发 every_commit 投递排队推荐");
    }

    [Fact]
    public async Task CommitTrigger_DeliversPendingHints_OnNewCommitEvent() {
        var rulesYaml = """
            version: 3
            categories:
              git: {enabled: true, label: "Git"}
              system: {enabled: true, label: "System"}
            delivery:
              on_commit: {label: "提交触发", triggers: [every_commit], flush_on_end: false}
            rules:
              git_worktree_overlap:
                category: git
                enabled: true
                hint: true
                email: false
                delivery: on_commit
            """;
        var rules = Infrastructure.Diagnostics.RuntimeEventRules.Parse(rulesYaml, "test");
        var log = CreateLog(out _, "env-src-commit-trigger");
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var source = new EnvironmentPerceptionSource(log, rules, [], () => now, () => 0L);
        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "ov-c1", Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/x", Summary = "分支重叠"
        });
        (await source.CollectAsync()).Events.Should().BeEmpty("无 commit 事件时保持排队");

        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "other-1", Kind = "git_branch", Key = "repo", NewValue = "feature/y"
        });
        (await source.CollectAsync()).Events.Should().BeEmpty("无关事件不触发 commit 原语");

        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "commit-1", Kind = "git_commit", Key = "repo", NewValue = "abcdef123456"
        });
        var delivered = await source.CollectAsync();
        delivered.Events.Should().ContainSingle(evt => evt.Severity == PerceptionEventSeverity.MustNotify
            && evt.Text.Contains("提交触发", StringComparison.Ordinal)
            && evt.Text.Contains("git_worktree_overlap", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CompactionReset_DoesNotRedeliverBaselineOrConsumedEvents() {
        var fs = new IO.FileSystem.InMemoryFileSystem();
        var dir = Path.Combine(Path.GetTempPath(), "env-src-compact");
        var log = new Infrastructure.Diagnostics.EnvironmentEventLog(dir, fs, maxLogBytes: 500);
        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "old", Kind = "file_stale_write", Key = "old.cs", Summary = "历史事件"
        });
        var now = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var source = new EnvironmentPerceptionSource(log, Infrastructure.Diagnostics.RuntimeEventRules.Default, [], () => now);
        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "a", Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/a", Summary = "alpha"
        });
        (await source.CollectAsync()).Events.Should().BeEmpty("normal 级未到间隔");
        for (var i = 0; i < 6; i++) {
            log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
                Id = $"x{i}", Kind = "git_worktree_overlap", Key = "repo", NewValue = $"feature/x{i}",
                Summary = "payload-" + new string('y', 120)
            });
        }
        log.Append(new Infrastructure.Diagnostics.EnvironmentEvent {
            Id = "tail", Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/tail", Summary = "tail-new"
        });

        source.FlushForEnd();
        var snapshot = await source.CollectAsync();

        var text = string.Join("\n", snapshot.Events.Select(static e => e.Text));
        text.Should().Contain("alpha");
        text.Should().Contain("tail-new");
        text.Should().NotContain("历史事件", "基线之前的历史事件不能被重放");
        snapshot.Events.Select(static e => e.EventId).Should().OnlyHaveUniqueItems();
    }
}