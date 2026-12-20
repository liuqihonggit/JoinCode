namespace Infra.Utils.Tests;

/// <summary>跨分支/worktree 重叠检测器（DSG072）— 文件交集、通知与快照去重。</summary>
public sealed class GitWorktreeOverlapDetectorTests {
    [Fact]
    public async Task ScanAsync_DetectsSharedFile_SendsEmail_AndDedupesBySnapshot() {
        var fs = new InMemoryFileSystem();
        var root = Path.Combine(Path.GetTempPath(), "overlap-main");
        var other = Path.Combine(Path.GetTempPath(), "overlap-feature");
        var stateDir = Path.Combine(Path.GetTempPath(), "overlap-state");
        fs.CreateDirectory(Path.Combine(root, ".git"));
        fs.CreateDirectory(Path.Combine(other, ".git"));
        var log = new EnvironmentEventLog(stateDir, fs);
        var notifier = new RuntimeNotifier(stateDir, fs, new EmailChannelConfig());
        var router = new EnvironmentEventRouter(log, RuntimeEventRules.Default, notifier);
        var fake = new FakeGitRunner(root, other);
        var detector = new GitWorktreeOverlapDetector(
            fake, fs, log, router, () => DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

        var first = await detector.ScanAsync(root);
        var evt = first.Should().ContainSingle().Subject;
        evt.Kind.Should().Be("git_worktree_overlap");
        evt.Action.Should().Be("notify_human");
        evt.Paths.Should().Contain("src/shared.cs");
        evt.Paths.Should().NotContain("src/only-main.cs");
        evt.OldValue.Should().Be("main");
        evt.NewValue.Should().Be("feature/x");
        fs.EnumerateFiles(Path.Combine(stateDir, "outbox"), "*.eml", SearchOption.TopDirectoryOnly)
            .Should().ContainSingle("重叠命中后规则直接写邮件");

        var second = await detector.ScanAsync(root);
        second.Should().BeEmpty("重叠签名未变不应重复产生事件");
        log.ReadInbox(20).Unread.Should().Be(1);
        fs.EnumerateFiles(Path.Combine(stateDir, "outbox"), "*.eml", SearchOption.TopDirectoryOnly)
            .Should().ContainSingle("去重后不重复发邮件");
    }

    private sealed class FakeGitRunner(string root, string other) : IGitCommandRunner {
        public Task<GitCommandResult> ExecuteAsync(string arguments, string? workingDirectory = null, CancellationToken ct = default) {
            var output = arguments switch {
                "worktree list --porcelain" =>
                    $"worktree {root}\nHEAD aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\nbranch refs/heads/main\n\n" +
                    $"worktree {other}\nHEAD bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\nbranch refs/heads/feature/x\n",
                _ when arguments.StartsWith("branch --sort=", StringComparison.Ordinal) => "* main\n  feature/x\n",
                _ when arguments.StartsWith("log -1 --format=%ct ", StringComparison.Ordinal) => DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ when arguments.Contains("status --porcelain", StringComparison.Ordinal) =>
                    string.Equals(workingDirectory, root, StringComparison.OrdinalIgnoreCase)
                        ? " M src/shared.cs\n?? src/only-main.cs\n"
                        : " M src/shared.cs\n M src/only-feature.cs\n",
                _ when arguments.StartsWith("merge-base", StringComparison.Ordinal) => "0123456789abcdef0123456789abcdef01234567\n",
                _ when arguments.Contains("diff --name-only", StringComparison.Ordinal) && arguments.EndsWith(" HEAD", StringComparison.Ordinal) =>
                    "src/only-main.cs\n",
                _ when arguments.Contains("diff --name-only", StringComparison.Ordinal) => "src/only-feature.cs\n",
                _ => string.Empty,
            };
            return Task.FromResult(new GitCommandResult { Success = true, Output = output, ExitCode = 0 });
        }

        public Task<MergeConflictResult> DetectMergeConflictAsync(
            string branch1, string branch2, string? workingDirectory = null, CancellationToken ct = default) =>
            Task.FromResult(new MergeConflictResult { HasConflict = false });

        public Task<StaleConflictMarkerResult> DetectStaleConflictMarkersAsync(string? workingDirectory = null, CancellationToken ct = default) =>
            Task.FromResult(new StaleConflictMarkerResult { HasStaleMarkers = false });
    }
}