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