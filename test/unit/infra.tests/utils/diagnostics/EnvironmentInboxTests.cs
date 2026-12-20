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
    public void RuntimeEventRules_Default_ResolvesExpectedActionsAndRejectsInvalid() {
        var overlap = RuntimeEventRules.Default.Resolve("git_worktree_overlap");
        overlap.Action.Should().Be("notify_human");
        overlap.Email.Should().BeTrue();
        overlap.Hint.Should().BeTrue();
        overlap.Category.Should().Be("git");
        overlap.Delivery.Should().Be("normal");
        overlap.Bootstrap.Should().BeTrue();
        RuntimeEventRules.Default.Resolve("git_branch").Action.Should().Be("inbox");
        RuntimeEventRules.Default.Resolve("unknown_kind").Action.Should().Be("inbox");
        RuntimeEventRules.Default.Categories.Should().ContainKeys("git", "file", "task", "time", "config", "ci", "system");
        RuntimeEventRules.Default.DeliveryLevels["urgent"].Cadence.Should().Be(RuntimeDeliveryCadence.EveryStep);
        RuntimeEventRules.Default.DeliveryLevels["normal"].IntervalSeconds.Should().Be(600);
        RuntimeEventRules.Default.DeliveryLevels["normal"].FlushOnEnd.Should().BeTrue();
        RuntimeEventRules.Default.DeliveryLevels["timer"].Cadence.Should().Be(RuntimeDeliveryCadence.Timer);
        RuntimeEventRules.Default.IsEnabled("git_worktree_overlap").Should().BeTrue();

        var invalid = """
            version: 2
            categories:
              git: {enabled: true, label: "Git"}
              system: {enabled: true, label: "System"}
            delivery:
              urgent: {label: "1-紧急", cadence: every_step, interval_seconds: 0, flush_on_end: true}
            rules:
              broken:
                category: git
                enabled: true
                action: call_ai
                hint: true
                email: false
                delivery: urgent
            """;
        Action act = () => RuntimeEventRules.Parse(invalid, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*action*");

        var oldVersion = "version: 1\nrules: {}";
        Action oldAct = () => RuntimeEventRules.Parse(oldVersion, "test");
        oldAct.Should().Throw<InvalidOperationException>().WithMessage("*version*");
    }

    [Fact]
    public void RuntimeEventRules_CategoryAndRuleDisabled_DropsEventsSilently() {
        var disabledYaml = """
            version: 2
            categories:
              git: {enabled: false, label: "Git"}
              system: {enabled: true, label: "System"}
            delivery:
              urgent: {label: "1-紧急", cadence: every_step, interval_seconds: 0, flush_on_end: true}
              normal: {label: "2-一般", cadence: todo_round_or_interval, interval_seconds: 600, flush_on_end: true}
            rules:
              git_worktree_overlap:
                category: git
                enabled: true
                action: notify_human
                hint: true
                email: true
                delivery: normal
              file_stale_write:
                category: system
                enabled: false
                action: guard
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
        routed.Action.Should().Be("notify_human");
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
            Action = "notify_human",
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
        xml.Should().Contain("action=\"notify_human\"");
    }

    [Fact]
    public void HintPublisher_DeliversOnlyHintEvents_TruncatesAndAdvancesCursor() {
        var fs = new InMemoryFileSystem();
        var stateDir = Path.Combine(Path.GetTempPath(), "env-hint-test");
        var log = new EnvironmentEventLog(stateDir, fs);
        log.Append(new EnvironmentEvent { Kind = "git_branch", Key = "repo", NewValue = "dev" });
        log.Append(new EnvironmentEvent {
            Kind = "git_worktree_overlap",
            Key = "repo",
            NewValue = "feature/x",
            Summary = "main 与 feature/x 同时修改 <2> 个文件",
            Paths = ["a.cs", "b.cs"],
        });
        var publisher = new EnvironmentHintPublisher(log, fs, RuntimeEventRules.Default, _ => { });
        var mailbox = new FakeMailbox();

        publisher.DeliverPending(mailbox, "session-1").Should().Be(1);

        mailbox.Items.Should().ContainSingle();
        mailbox.Items[0].Should().StartWith("<environment_hint kind=\"git_worktree_overlap\" ignorable=\"true\">");
        mailbox.Items[0].Should().Contain("&lt;2&gt;");
        mailbox.Items[0].Should().Contain("可忽略");
        publisher.DeliverPending(mailbox, "session-1").Should().Be(0, "游标推进后不重复投递");

        var truncated = EnvironmentHintPublisher.FormatHint(
            new EnvironmentEvent { Kind = "config_changed", Summary = new string('x', 100) }, 40);
        truncated.Length.Should().BeLessThan(130);
        truncated.Should().NotContain(new string('x', 100));
        truncated.Should().Contain("…</environment_hint>");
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
        routed.Action.Should().Be("guard");
        routed.Source.Should().Be("file");
        log.ReadInbox(20, "file_stale_write").Unread.Should().Be(1);
        fs.FileExists(Path.Combine(stateDir, "outbox")).Should().BeFalse("file_stale_write 不直接发邮件");
    }

    private sealed class FakeMailbox : ISteerInputMailbox {
        public List<string> Items { get; } = [];
        public void Enqueue(string sessionId, string text) => Items.Add(text);
        public bool HasPending(string sessionId) => Items.Count > 0;
        public IReadOnlyList<string> DrainAll(string sessionId) {
            var copy = Items.ToList();
            Items.Clear();
            return copy;
        }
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