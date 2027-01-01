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

    [Fact]
    public async Task DetectAsync_ReturnsFreshConflict_WithoutWritingInboxOrSnapshot() {
        var fs = new InMemoryFileSystem();
        var root = Path.Combine(Path.GetTempPath(), "overlap-detect-main");
        var other = Path.Combine(Path.GetTempPath(), "overlap-detect-feature");
        var stateDir = Path.Combine(Path.GetTempPath(), "overlap-detect-state");
        fs.CreateDirectory(Path.Combine(root, ".git"));
        fs.CreateDirectory(Path.Combine(other, ".git"));
        var log = new EnvironmentEventLog(stateDir, fs);
        var fake = new FakeGitRunner(root, other);
        var detector = new GitWorktreeOverlapDetector(fake, fs, log);

        var conflicts = await detector.DetectAsync(root);

        var conflict = conflicts.Should().ContainSingle().Subject;
        conflict.CurrentBranch.Should().Be("main");
        conflict.OtherLabel.Should().Be("feature/x");
        conflict.OtherRef.Should().Be("feature/x");
        conflict.Paths.Should().ContainSingle("src/shared.cs");
        conflict.Severity.Should().Be("warn");
        conflict.MergeConflict.Should().BeFalse();
        log.ReadInbox(20).Total.Should().Be(0, "fresh 探测不写事件");
        fs.FileExists(Path.Combine(stateDir, "outbox")).Should().BeFalse();
        fs.EnumerateFiles(stateDir, "git-overlap-*.json", SearchOption.TopDirectoryOnly).Should().BeEmpty();
    }

    [Fact]
    public void ConflictFormatter_BuildsBootstrapWithPresetsAndEscapes() {
        var xml = EnvironmentConflictFormatter.FormatBootstrap([
            new EnvironmentConflict {
                Root = "/repo",
                CurrentBranch = "main",
                OtherLabel = "feature/<x>",
                OtherRef = "feature/<x>",
                Paths = ["src/a.cs", "src/b.cs"],
                Severity = "critical",
                MergeConflict = true,
            },
        ]);

        xml.Should().StartWith("<bootstrap_conflict ");
        xml.Should().Contain("severity=\"critical\"");
        xml.Should().Contain("conflict=\"true\"");
        xml.Should().Contain("feature/&lt;x&gt;");
        xml.Should().Contain("inspect_diff: git diff --stat main...feature/&lt;x&gt; -- src/a.cs src/b.cs");
        xml.Should().Contain("inspect_conflict: git merge-tree --write-tree --name-only main feature/&lt;x&gt;");
        xml.Should().Contain("stash_local: git stash push -m jcc-conflict -- src/a.cs src/b.cs");
        xml.Should().Contain("continue_guarded: 保留现状继续");
        xml.Should().Contain("不自动执行");

        var truncated = EnvironmentConflictFormatter.FormatBootstrap([
            new EnvironmentConflict {
                Root = "/repo",
                CurrentBranch = "main",
                OtherLabel = "feature/x",
                OtherRef = "feature/x",
                Paths = ["src/a.cs"],
            },
        ], maxChars: 120);
        truncated.Length.Should().BeLessThanOrEqualTo(120);
        truncated.Should().EndWith("</bootstrap_conflict>");
    }

    [Fact]
    public async Task DetectAsync_SameHeadSkipsCommittedDiff_ButStillFindsDirtyOverlap() {
        var fs = new InMemoryFileSystem();
        var root = Path.Combine(Path.GetTempPath(), "overlap-samehead-main");
        var other = Path.Combine(Path.GetTempPath(), "overlap-samehead-feature");
        var stateDir = Path.Combine(Path.GetTempPath(), "overlap-samehead-state");
        fs.CreateDirectory(Path.Combine(root, ".git"));
        fs.CreateDirectory(Path.Combine(other, ".git"));
        var log = new EnvironmentEventLog(stateDir, fs);
        var fake = new SameHeadFakeGitRunner(root, other);
        var detector = new GitWorktreeOverlapDetector(fake, fs, log);

        var conflicts = await detector.DetectAsync(root);

        var conflict = conflicts.Should().ContainSingle().Subject;
        conflict.Paths.Should().Contain("src/shared.cs");
        fake.MergeBaseCalls.Should().Be(0, "同 HEAD 候选跳过 merge-base");
        fake.DiffCalls.Should().Be(0, "同 HEAD 候选跳过两侧 diff");
    }

    private sealed class FakeGitRunner(string root, string other) : IGitCommandRunner {
        public int MergeBaseCalls { get; private set; }
        public int DiffCalls { get; private set; }

        public Task<GitCommandResult> ExecuteAsync(string arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) {
            var output = arguments switch {
                "worktree list --porcelain" =>
                    $"worktree {root}\nHEAD aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\nbranch refs/heads/main\n\n" +
                    $"worktree {other}\nHEAD bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\nbranch refs/heads/feature/x\n",
                _ when arguments.StartsWith("for-each-ref", StringComparison.Ordinal) =>
                    $"main\taaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\t1766275600\n" +
                    $"feature/x\tbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\t1766275600\n",
                _ when arguments.Contains("status --porcelain", StringComparison.Ordinal) =>
                    string.Equals(workingDirectory?.Value, root, StringComparison.OrdinalIgnoreCase)
                        ? " M src/shared.cs\n?? src/only-main.cs\n"
                        : " M src/shared.cs\n M src/only-feature.cs\n",
                _ when arguments.StartsWith("merge-base", StringComparison.Ordinal) =>
                    "0123456789abcdef0123456789abcdef01234567\n",
                _ when arguments.Contains("diff --name-only", StringComparison.Ordinal) && arguments.EndsWith(" HEAD", StringComparison.Ordinal) =>
                    "src/only-main.cs\n",
                _ when arguments.Contains("diff --name-only", StringComparison.Ordinal) =>
                    "src/only-feature.cs\n",
                _ => string.Empty,
            };
            if (arguments.StartsWith("merge-base", StringComparison.Ordinal)) MergeBaseCalls++;
            if (arguments.Contains("diff --name-only", StringComparison.Ordinal)) DiffCalls++;
            return Task.FromResult(new GitCommandResult { Success = true, Output = output, ExitCode = 0 });
        }

        public Task<GitCommandResult> ExecuteArgvAsync(IReadOnlyList<string> arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            ExecuteAsync(string.Join(' ', arguments), workingDirectory, ct);

        public Task<MergeConflictResult> DetectMergeConflictAsync(
            string branch1, string branch2, DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            Task.FromResult(new MergeConflictResult { HasConflict = false });

        public Task<StaleConflictMarkerResult> DetectStaleConflictMarkersAsync(DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            Task.FromResult(new StaleConflictMarkerResult { HasStaleMarkers = false });
    }

    /// <summary>同 HEAD 夹具：worktree 与分支尖端 sha 均等于当前 HEAD，committed diff 应被整体跳过。</summary>
    private sealed class SameHeadFakeGitRunner(string root, string other) : IGitCommandRunner {
        private const string ShaA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        public int MergeBaseCalls { get; private set; }
        public int DiffCalls { get; private set; }

        public Task<GitCommandResult> ExecuteAsync(string arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) {
            var output = arguments switch {
                "worktree list --porcelain" =>
                    $"worktree {root}\nHEAD {ShaA}\nbranch refs/heads/main\n\n" +
                    $"worktree {other}\nHEAD {ShaA}\nbranch refs/heads/feature/x\n",
                _ when arguments.StartsWith("for-each-ref", StringComparison.Ordinal) =>
                    $"main\t{ShaA}\t1766275600\n" +
                    $"feature/x\t{ShaA}\t1766275600\n",
                _ when arguments.Contains("status --porcelain", StringComparison.Ordinal) =>
                    string.Equals(workingDirectory?.Value, root, StringComparison.OrdinalIgnoreCase)
                        ? " M src/shared.cs\n"
                        : " M src/shared.cs\n",
                _ when arguments.StartsWith("merge-base", StringComparison.Ordinal) =>
                    "0123456789abcdef0123456789abcdef01234567\n",
                _ when arguments.Contains("diff --name-only", StringComparison.Ordinal) =>
                    "src/only-feature.cs\n",
                _ => string.Empty,
            };
            if (arguments.StartsWith("merge-base", StringComparison.Ordinal)) MergeBaseCalls++;
            if (arguments.Contains("diff --name-only", StringComparison.Ordinal)) DiffCalls++;
            return Task.FromResult(new GitCommandResult { Success = true, Output = output, ExitCode = 0 });
        }

        public Task<GitCommandResult> ExecuteArgvAsync(IReadOnlyList<string> arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            ExecuteAsync(string.Join(' ', arguments), workingDirectory, ct);

        public Task<MergeConflictResult> DetectMergeConflictAsync(
            string branch1, string branch2, DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            Task.FromResult(new MergeConflictResult { HasConflict = false });

        public Task<StaleConflictMarkerResult> DetectStaleConflictMarkersAsync(DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            Task.FromResult(new StaleConflictMarkerResult { HasStaleMarkers = false });
    }
}