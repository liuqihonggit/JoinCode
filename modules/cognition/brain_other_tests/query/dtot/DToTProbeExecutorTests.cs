namespace Core.Tests.Query.DToT;

/// <summary>
/// 探针执行器 — S2 完成度验证优先走 git grep（毫秒级），不可用时退回文件扫描（DSG055 §8.6）。
/// </summary>
[Collection("DToT-Env")]
public sealed class DToTProbeExecutorTests {
    private sealed class FakeGit : IGitCommandRunner {
        private readonly GitCommandResult _result;
        public FakeGit(string output, int exitCode = 0) =>
            _result = new GitCommandResult { Success = exitCode == 0, ExitCode = exitCode, Output = output };

        public int Calls { get; private set; }

        public Task<GitCommandResult> ExecuteAsync(string arguments, string? workingDirectory = null, CancellationToken ct = default) {
            Calls++;
            return Task.FromResult(_result);
        }

        public Task<MergeConflictResult> DetectMergeConflictAsync(string branch1, string branch2, string? workingDirectory = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<StaleConflictMarkerResult> DetectStaleConflictMarkersAsync(string? workingDirectory = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private static DToTProbeExecutor CreateProbes(IOFileSystem fileSystem, IGitCommandRunner git) =>
        new(Path.GetTempPath(), git, fileSystem, Path.Combine(Path.GetTempPath(), "dtot-no-memory"));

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
