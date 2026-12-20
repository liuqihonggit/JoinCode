namespace Infra.Utils.Tests;

/// <summary>环境事件惰性收件箱（DSG071）：基线、变化事件、游标只读与 mark-read。</summary>
public sealed class EnvironmentInboxTests {
    [Fact]
    public async Task Monitor_ObservesCommitAndBranchChanges_AndCursorControlsUnread() {
        var fs = new InMemoryFileSystem();
        var log = new EnvironmentEventLog("/env-inbox-test", fs);
        var monitor = new EnvironmentMonitor(fs, log);
        var repo = Path.Combine(Path.GetTempPath(), "fake-repo-dsg071");
        var gitDir = Path.Combine(repo, ".git");
        var refsDir = Path.Combine(gitDir, "refs", "heads");
        fs.CreateDirectory(refsDir);
        await fs.WriteAllText(Path.Combine(gitDir, "HEAD"), "ref: refs/heads/main\n");
        await fs.WriteAllText(Path.Combine(refsDir, "main"), "1111111111111111111111111111111111111111\n");

        monitor.Observe(repo);
        log.ReadInbox(20).Unread.Should().Be(0, "首次观测只建立基线，不产生噪声事件");

        await fs.WriteAllText(Path.Combine(refsDir, "main"), "2222222222222222222222222222222222222222\n");
        monitor.Observe(repo);
        var afterCommit = log.ReadInbox(20);
        afterCommit.Unread.Should().Be(1);
        afterCommit.Events.Should().ContainSingle();
        afterCommit.Events[0].Kind.Should().Be("git_commit");
        afterCommit.Events[0].NewValue.Should().StartWith("222222222222");

        await fs.WriteAllText(Path.Combine(gitDir, "HEAD"), "ref: refs/heads/feature\n");
        await fs.WriteAllText(Path.Combine(refsDir, "feature"), "2222222222222222222222222222222222222222\n");
        monitor.Observe(repo);
        var afterBranch = log.ReadInbox(20);
        afterBranch.Unread.Should().Be(2);
        afterBranch.Events[1].Kind.Should().Be("git_branch");
        afterBranch.Events[1].NewValue.Should().Be("feature");

        // 默认读取不推进游标；显式 MarkRead 后才清零。
        log.ReadInbox(20).Unread.Should().Be(2);
        log.MarkRead();
        log.ReadInbox(20).Unread.Should().Be(0);
    }

    [Fact]
    public void RuntimeEventRules_Default_ResolvesExpectedFlagsAndRejectsInvalid() {
        var overlap = RuntimeEventRules.Default.Resolve("git_worktree_overlap");
        overlap.Email.Should().BeTrue();
        overlap.Hint.Should().BeTrue();
        overlap.Category.Should().Be("git");
        overlap.Delivery.Should().Be("normal");
        overlap.Bootstrap.Should().BeTrue();
        RuntimeEventRules.Default.Resolve("git_branch").Hint.Should().BeFalse();
        RuntimeEventRules.Default.Resolve("unknown_kind").Hint.Should().BeFalse();
        RuntimeEventRules.Default.Resolve("environment_round_zero").Hint.Should().BeTrue();
        RuntimeEventRules.Default.RoundZero.Tools.Should().Contain(["python", "powershell", "node"]);
        RuntimeEventRules.Default.RoundZero.InstructionFiles.Should().Contain(["AGENTS.md", "CLAUDE.md"]);
        RuntimeEventRules.Default.RoundZero.ToolTimeoutMs.Should().BePositive();
        RuntimeEventRules.Default.RoundZero.InstallMode.Should().Be(RuntimeRoundZeroConfig.InstallModeRecommend);
        RuntimeEventRules.Default.RoundZero.InstallTimeoutMs.Should().BePositive();
        RuntimeEventRules.Default.RoundZero.UniversalRecommendTools.Should().Contain("python");
        RuntimeEventRules.Default.RoundZero.ProjectMarkers.Should().ContainKey("node");
        RuntimeEventRules.Default.RoundZero.ProjectMarkers["node"].Should().Contain("package.json");
        RuntimeEventRules.Default.Categories.Should().ContainKeys("git", "file", "system");
        var urgent = RuntimeEventRules.Default.DeliveryLevels["urgent"];
        urgent.HasTrigger(RuntimeDeliveryTrigger.EveryStep).Should().BeTrue();
        urgent.Triggers.Should().ContainSingle();
        var normal = RuntimeEventRules.Default.DeliveryLevels["normal"];
        normal.HasTrigger(RuntimeDeliveryTrigger.RoundZero).Should().BeTrue();
        normal.HasTrigger(RuntimeDeliveryTrigger.Round).Should().BeTrue();
        normal.HasTrigger(RuntimeDeliveryTrigger.EveryCommit).Should().BeTrue();
        normal.HasTrigger(RuntimeDeliveryTrigger.Interval).Should().BeTrue();
        normal.IntervalSeconds.Should().Be(600, "10 分钟由 interval_seconds 显式声明");
        normal.FlushOnEnd.Should().BeTrue();
        var timer = RuntimeEventRules.Default.DeliveryLevels["timer"];
        timer.HasTrigger(RuntimeDeliveryTrigger.Timer).Should().BeTrue();
        timer.TimerSeconds.Should().Be(300);
        RuntimeEventRules.Default.IsEnabled("git_worktree_overlap").Should().BeTrue();
    }

    [Fact]
    public void RuntimeEventRules_Parse_RejectsInvalidTriggersAndVersion() {
        var invalid = """
            version: 3
            categories:
              git: {enabled: true, label: "Git"}
              system: {enabled: true, label: "System"}
            delivery:
              urgent: {label: "1-紧急", triggers: [every_step], flush_on_end: true}
            rules:
              broken:
                category: git
                enabled: true
                hint: maybe
                email: false
                delivery: urgent
            """;
        Action act = () => RuntimeEventRules.Parse(invalid, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*hint*");

        var mixed = """
            version: 3
            categories:
              git: {enabled: true, label: "Git"}
              system: {enabled: true, label: "System"}
            delivery:
              bad: {label: "bad", triggers: [every_step, round], flush_on_end: true}
            rules:
              broken: {category: git, enabled: true, hint: true, email: false, delivery: bad}
            """;
        Action mixedAct = () => RuntimeEventRules.Parse(mixed, "test");
        mixedAct.Should().Throw<InvalidOperationException>().WithMessage("*every_step*");

        var missingInterval = """
            version: 3
            categories:
              git: {enabled: true, label: "Git"}
            delivery:
              bad: {label: "bad", triggers: [interval], flush_on_end: true}
            rules:
              broken: {category: git, enabled: true, hint: true, email: false, delivery: bad}
            """;
        Action missingAct = () => RuntimeEventRules.Parse(missingInterval, "test");
        missingAct.Should().Throw<InvalidOperationException>().WithMessage("*interval_seconds*");

        var oldVersion = "version: 2\nrules: {}";
        Action oldAct = () => RuntimeEventRules.Parse(oldVersion, "test");
        oldAct.Should().Throw<InvalidOperationException>().WithMessage("*version*");
    }

    [Fact]
    public void RuntimeEventRules_RoundZero_RejectsUnsupportedToolAndBadPath() {
        const string head = """
            version: 3
            categories:
              git: {enabled: true, label: "Git"}
            delivery:
              urgent: {label: "1-紧急", triggers: [every_step], flush_on_end: true}
            rules:
              broken: {category: git, enabled: true, hint: true, email: false, delivery: urgent}
            round_zero:
            """;
        var badTool = head + "\n  tools: [nope]\n  tool_timeout_ms: 1000\n";
        Action toolAct = () => RuntimeEventRules.Parse(badTool, "test");
        toolAct.Should().Throw<InvalidOperationException>().WithMessage("*不支持的工具*");

        var badPath = head + "\n  tools: [python]\n  tool_timeout_ms: 1000\n  instruction_files: [../AGENTS.md]\n";
        Action pathAct = () => RuntimeEventRules.Parse(badPath, "test");
        pathAct.Should().Throw<InvalidOperationException>().WithMessage("*相对路径*");

        var badMode = head + "\n  tools: [python]\n  tool_timeout_ms: 1000\n  install_mode: magic\n";
        Action modeAct = () => RuntimeEventRules.Parse(badMode, "test");
        modeAct.Should().Throw<InvalidOperationException>().WithMessage("*install_mode*");

        var backgroundWithoutTimeout = head + "\n  tools: [python]\n  tool_timeout_ms: 1000\n  install_mode: background\n";
        Action timeoutAct = () => RuntimeEventRules.Parse(backgroundWithoutTimeout, "test");
        timeoutAct.Should().Throw<InvalidOperationException>().WithMessage("*install_timeout_ms*");
    }

    [Fact]
    public void RuntimeEventRules_CategoryAndRuleDisabled_DropsEventsSilently() {
        var disabledYaml = """
            version: 3
            categories:
              git: {enabled: false, label: "Git"}
              system: {enabled: true, label: "System"}
            delivery:
              urgent: {label: "1-紧急", triggers: [every_step], flush_on_end: true}
              normal: {label: "2-一般", triggers: [round, interval], interval_seconds: 600, flush_on_end: true}
            rules:
              git_worktree_overlap:
                category: git
                enabled: true
                hint: true
                email: true
                delivery: normal
              file_stale_write:
                category: system
                enabled: false
                hint: true
                email: false
                delivery: urgent
            """;
        var rules = RuntimeEventRules.Parse(disabledYaml, "test");
        rules.IsEnabled("git_worktree_overlap").Should().BeFalse("分类停用优先于规则启用");
        rules.IsEnabled("file_stale_write").Should().BeFalse("规则停用生效");

        var fs = new InMemoryFileSystem();
        var stateDir = Path.Combine(Path.GetTempPath(), "env-disabled-test");
        var log = new EnvironmentEventLog(stateDir, fs);
        var notifier = new RuntimeNotifier(stateDir, fs, new EmailChannelConfig());
        var router = new EnvironmentEventRouter(log, rules, notifier);
        router.Route(new EnvironmentEvent { Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature" });
        router.Route(new EnvironmentEvent { Kind = "file_stale_write", Key = "a.cs" });

        log.ReadInbox(20).Total.Should().Be(0);
        fs.FileExists(Path.Combine(stateDir, "outbox")).Should().BeFalse();
    }

    [Fact]
    public void Router_RoutesInboxAndSendsOutboxEmail_WithCooldownDedupe() {
        var fs = new InMemoryFileSystem();
        var log = new EnvironmentEventLog("/env-router-test", fs);
        var notifier = new RuntimeNotifier("/env-router-test", fs, new EmailChannelConfig());
        var router = new EnvironmentEventRouter(log, RuntimeEventRules.Default, notifier);
        var repo = Path.Combine(Path.GetTempPath(), "repo");
        var evt = new EnvironmentEvent {
            Kind = "git_worktree_overlap",
            Key = repo,
            OldValue = "main",
            NewValue = "feature/x",
            Source = "git",
            Summary = "main 与 feature/x 同时修改了 src/a.cs",
            Paths = ["src/a.cs"],
        };

        var routed = router.Route(evt);
        routed.Id.Should().NotBeEmpty();
        routed.Ts.Should().NotBeEmpty();
        fs.EnumerateFiles(Path.Combine("/env-router-test", "outbox"), "*.eml", SearchOption.TopDirectoryOnly)
            .Should().ContainSingle("首轮命中应直接写一封邮件");

        router.Route(evt);
        fs.EnumerateFiles(Path.Combine("/env-router-test", "outbox"), "*.eml", SearchOption.TopDirectoryOnly)
            .Should().ContainSingle("冷却期内同类事件只通知一次");
        log.ReadInbox(20).Unread.Should().Be(2);

        router.Route(new EnvironmentEvent { Kind = "git_branch", Key = repo, NewValue = "feature/y" });
        fs.EnumerateFiles(Path.Combine("/env-router-test", "outbox"), "*.eml", SearchOption.TopDirectoryOnly)
            .Should().ContainSingle("inbox-only 事件不发邮件");
    }

    [Fact]
    public void Inbox_FilterByKind_AndFormatterShowsRichFields() {
        var fs = new InMemoryFileSystem();
        var log = new EnvironmentEventLog("/env-filter-test", fs);
        log.Append(new EnvironmentEvent {
            Kind = "git_branch", Key = "repo", OldValue = "main", NewValue = "dev",
        });
        log.Append(new EnvironmentEvent {
            Kind = "git_worktree_overlap",
            Key = "repo",
            NewValue = "feature/x",
            Summary = "重叠 <2> 文件",
            Paths = ["a.cs", "b.cs"],
        });

        var filtered = log.ReadInbox(20, "git_worktree_overlap");
        filtered.Unread.Should().Be(1);
        filtered.Total.Should().Be(1);
        filtered.Events.Should().ContainSingle();
        var xml = EnvironmentInboxFormatter.RenderXml(filtered);
        xml.Should().Contain("summary=\"重叠 &lt;2&gt; 文件\"");
        xml.Should().Contain("paths=\"a.cs,b.cs\"");
        xml.Should().NotContain("action=");
    }

    [Fact]
    public void Inbox_MarkReadByKind_DoesNotClearOtherKinds() {
        var fs = new InMemoryFileSystem();
        var log = new EnvironmentEventLog("/env-kind-cursor-test", fs);
        log.Append(new EnvironmentEvent { Kind = "git_branch", Key = "repo", NewValue = "dev" });
        log.Append(new EnvironmentEvent { Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/x" });
        log.Append(new EnvironmentEvent { Kind = "git_branch", Key = "repo", NewValue = "main" });

        log.MarkRead("git_worktree_overlap");

        log.ReadInbox(20, "git_worktree_overlap").Unread.Should().Be(0);
        log.ReadInbox(20, "git_branch").Unread.Should().Be(2, "只标记指定类型，不影响其他类型未读");
        var globalView = log.ReadInbox(20);
        globalView.Unread.Should().Be(2);
        globalView.Events.Should().OnlyContain(e => e.Kind == "git_branch");

        log.MarkRead("git_branch");
        log.ReadInbox(20).Unread.Should().Be(0, "全部类型标记后全局未读清零");
    }

    [Fact]
    public void EventLog_ReadSince_ReadsOnlyAppendedBytes() {
        var fs = new InMemoryFileSystem();
        var log = new EnvironmentEventLog("/env-incremental-test", fs);
        log.Append(new EnvironmentEvent { Id = "e1", Kind = "git_branch", Key = "repo", NewValue = "dev" });
        log.Append(new EnvironmentEvent { Id = "e2", Kind = "git_commit", Key = "repo", NewValue = "aaa" });
        var offset = log.CurrentByteLength();

        var none = log.ReadSince(offset, out var sameOffset);
        none.Should().BeEmpty();
        sameOffset.Should().Be(offset);

        log.Append(new EnvironmentEvent { Id = "e3", Kind = "git_branch", Key = "repo", NewValue = "main" });
        var added = log.ReadSince(offset, out var nextOffset);
        added.Should().ContainSingle().Which.Id.Should().Be("e3");
        nextOffset.Should().BeGreaterThan(offset);
        log.ReadSince(nextOffset, out _).Should().BeEmpty();
    }

    [Fact]
    public void EventLog_AppendBeyondLimit_CompactsKeepingNewestHalf() {
        var fs = new InMemoryFileSystem();
        var log = new EnvironmentEventLog("/env-compact-test", fs, maxLogBytes: 400);
        for (var i = 0; i < 5; i++) {
            log.Append(new EnvironmentEvent {
                Id = $"e{i}", Kind = "git_branch", Key = "repo", NewValue = $"b{i}", Summary = new string('s', 100)
            });
        }

        var remaining = log.ReadAllEvents();
        remaining.Count.Should().BeLessThan(5, "超过上限后压缩保留最新一半");
        remaining[^1].Id.Should().Be("e4");
        log.TryGetCurrentLastEventId(out var lastId).Should().BeTrue();
        lastId.Should().Be("e4");
    }

    [Fact]
    public void Router_ReportFileStaleWrite_RoutesGuardAndSkipsEmail() {
        var fs = new InMemoryFileSystem();
        var stateDir = Path.Combine(Path.GetTempPath(), "env-stale-route-test");
        var log = new EnvironmentEventLog(stateDir, fs);
        var notifier = new RuntimeNotifier(stateDir, fs, new EmailChannelConfig());
        var router = new EnvironmentEventRouter(log, RuntimeEventRules.Default, notifier);

        var routed = router.ReportFileStaleWrite(Path.Combine(stateDir, "a.txt"), 2000, 1000);

        routed.Kind.Should().Be("file_stale_write");
        routed.Source.Should().Be("file");
        log.ReadInbox(20, "file_stale_write").Unread.Should().Be(1);
        fs.FileExists(Path.Combine(stateDir, "outbox")).Should().BeFalse("file_stale_write 不直接发邮件");
    }

    [Fact]
    public void Formatter_RendersEscapedXml() {
        var key = Path.Combine("root", "a&b");
        var summary = new EnvironmentInboxSummary {
            Unread = 1,
            Total = 2,
            Events = [new EnvironmentEvent {
                Ts = "2026-12-21T00:00:00Z",
                Kind = "git_branch",
                Key = key,
                OldValue = "main",
                NewValue = "<feature>",
            }],
        };

        var xml = EnvironmentInboxFormatter.RenderXml(summary);

        xml.Should().Contain("unread=\"1\"");
        xml.Should().Contain("total=\"2\"");
        xml.Should().Contain("a&amp;b");
        xml.Should().Contain("&lt;feature&gt;");
        xml.Should().NotContain("<feature>");
    }
}