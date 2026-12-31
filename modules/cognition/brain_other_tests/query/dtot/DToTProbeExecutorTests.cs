namespace Core.Tests.Query.DToT;

/// <summary>
/// 探针执行器 — S2 完成度验证优先走 git grep（毫秒级），不可用时退回文件扫描（DSG055 §8.6）。
/// </summary>
[Collection("DToT-Env")]
public sealed class DToTProbeExecutorTests {
    private sealed class FakeGit : IGitCommandRunner {
        private readonly Func<string, GitCommandResult> _handler;
        public FakeGit(string output, int exitCode = 0) =>
            _handler = _ => new GitCommandResult { Success = exitCode == 0, ExitCode = exitCode, Output = output };

        public FakeGit(Func<string, GitCommandResult> handler) => _handler = handler;

        public List<string> Arguments { get; } = [];

        public int Calls => Arguments.Count;

        public Task<GitCommandResult> ExecuteAsync(string arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) {
            Arguments.Add(arguments);
            return Task.FromResult(_handler(arguments));
        }

        public Task<GitCommandResult> ExecuteArgvAsync(IReadOnlyList<string> arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            ExecuteAsync(string.Join(' ', arguments), workingDirectory, ct);

        public Task<MergeConflictResult> DetectMergeConflictAsync(string branch1, string branch2, DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<StaleConflictMarkerResult> DetectStaleConflictMarkersAsync(DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private static DToTProbeExecutor CreateProbes(IOFileSystem fileSystem, IGitCommandRunner git) =>
        new(
            Path.GetTempPath(),
            git,
            fileSystem,
            memoryDirectory: Path.Combine(Path.GetTempPath(), "dtot-no-memory"));

    [Fact]
    public async Task SearchHistory_DocsUseGitGrep_WhenAvailable() {
        await using var fileSystem = new IOFileSystem();
        var git = new FakeGit(args => args.StartsWith("log", StringComparison.Ordinal)
            ? new GitCommandResult { Success = true, ExitCode = 0, Output = "abc123 feat: 接入 D-ToT 前置检查\n" }
            : new GitCommandResult {
                Success = true,
                ExitCode = 0,
                Output = "docs/implemented/task/TASK001-前置检查.md\ndocs/proposed/design/DSG001.md\ndocs/readme.png\nREADME.md\n",
            });
        var probes = CreateProbes(fileSystem, git);

        var result = await probes.SearchHistoryAsync("D-ToT 前置检查", CancellationToken.None);

        var docs = result.Hits.Single(hit => hit.Source == "docs");
        docs.HitCount.Should().Be(2, "只统计 docs/implemented 与 docs/proposed 下的 .md");
        docs.TopRefs.Should().Contain("docs/implemented/task/TASK001-前置检查.md");
        git.Arguments.Should().Contain(args => args.StartsWith("grep", StringComparison.Ordinal) && args.Contains("\"docs\""));
    }

    [Fact]
    public async Task VerifyCompletion_UsesGitGrepAndClassifiesTestFiles() {
        await using var fileSystem = new IOFileSystem();
        var git = new FakeGit("modules/cognition/brain_query/mw.cs\nmodules/cognition/brain_query_tests/mw.tests.cs\n");
        var probes = CreateProbes(fileSystem, git);

        var result = await probes.VerifyCompletionAsync("DToT 状态机", CancellationToken.None);

        result.Verdict.Should().Be(CompletionVerdict.Fully);
        result.EvidenceText.Should().Contain("git grep");
        result.TopRefs.Should().Contain("modules/cognition/brain_query/mw.cs");
        git.Calls.Should().Be(1, "S2 只允许一次 git grep，不逐文件起进程");
    }

    [Fact]
    public async Task VerifyCompletion_GitGrepUnavailable_FallsBackToScan() {
        await using var fileSystem = new IOFileSystem();
        var git = new FakeGit(string.Empty, exitCode: 128);
        var probes = CreateProbes(fileSystem, git);

        var result = await probes.VerifyCompletionAsync("DToT 状态机", CancellationToken.None);

        result.Verdict.Should().Be(CompletionVerdict.Absent);
        result.EvidenceText.Should().Contain("未找到 modules/test 目录");
        git.Calls.Should().Be(1);
    }
}
