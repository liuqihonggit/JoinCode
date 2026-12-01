namespace Core.Tests.Query.DToT;

/// <summary>
/// D-ToT 状态机行为 — 确定性转移、S3 跨轮恢复、回边限次（DSG055 §8.4/§8.7）。
/// 探针全部用假实现，测试不触盘、不跑 git。
/// </summary>
[Collection("DToT-Env")]
public sealed class DToTStateMachineTests {
    private const string SessionId = "s-dtot";
    private const string StateId = "dtot_s-dtot";
    private const string Questions = "Q1 purpose / Q2 defect / Q3 requirement_change";

    private sealed class FakeProbes : IDToTProbeExecutor {
        public int Hits { get; init; }
        public bool IncludeRefs { get; init; } = true;
        public CompletionVerdict Verdict { get; init; } = CompletionVerdict.Fully;
        public bool Throw { get; init; }
        public int HistoryCalls { get; private set; }

        public Task<DToTHistoryProbeResult> SearchHistoryAsync(string taskDescription, CancellationToken ct) {
            HistoryCalls++;
            if (Throw) {
                throw new InvalidOperationException("probe boom");
            }

            if (Hits == 0) {
                return Task.FromResult(new DToTHistoryProbeResult([]));
            }

            var refs = IncludeRefs ? new[] { "docs/implemented/x.md:1" } : [];
            return Task.FromResult(new DToTHistoryProbeResult([new DToTProbeHit("docs", "q", Hits, refs)]));
        }

        public Task<DToTCompletionProbeResult> VerifyCompletionAsync(string taskDescription, string historyEvidence, CancellationToken ct) {
            if (Throw) {
                throw new InvalidOperationException("probe boom");
            }

            var refs = Verdict == CompletionVerdict.Absent ? [] : new[] { "modules/x.cs:1" };
            return Task.FromResult(new DToTCompletionProbeResult(Verdict, $"verdict={Verdict}", refs));
        }
    }

    private static async Task<DToTRunResult> RunAsync(IDToTProbeExecutor probes, string input, DToTStateSnapshot? resume = null) {
        await using var fileSystem = new IOFileSystem();
        var graph = DToTGraphLoader.LoadConfigured(fileSystem).Graph;
        var machine = new DToTStateMachine(graph, probes, Questions);
        return await machine.RunAsync(SessionId, StateId, input, resume, CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task NonTaskInput_PassesThrough() {
        var result = await RunAsync(new FakeProbes(), "继续", null).ConfigureAwait(true);

        result.Terminal.Should().Be(DToTTerminal.Pass);
    }

    [Fact]
    public async Task NewTaskWithoutHistory_PassesThrough() {
        var result = await RunAsync(new FakeProbes { Hits = 0 }, "实现全新特性Xyz", null).ConfigureAwait(true);

        result.Terminal.Should().Be(DToTTerminal.Pass);
        result.Snapshot.Facts[DToTFacts.IsNewTask].BoolValue.Should().BeTrue();
    }

    [Fact]
    public async Task ExistingTaskWithoutAnswer_SuspendsAtClarifyWithQuestions() {
        var result = await RunAsync(new FakeProbes { Hits = 2 }, "实现增量编译优化", null).ConfigureAwait(true);

        result.Terminal.Should().Be(DToTTerminal.Suspended);
        result.SuspendNodeId.Should().Be(DToTNodes.ClarifyIntent);
        result.OutputText.Should().Contain("Q1 purpose");
        result.Snapshot.S3Turns.Should().Be(1);
    }

    [Fact]
    public async Task ResumeWithPurpose_ShortCircuitsWithoutModel() {
        var probes = new FakeProbes { Hits = 2 };
        var first = await RunAsync(probes, "实现增量编译优化", null).ConfigureAwait(true);

        var second = await RunAsync(probes, "1", first.Snapshot).ConfigureAwait(true);

        second.Terminal.Should().Be(DToTTerminal.ShortCircuitEcho);
        second.OutputText.Should().Contain("未调用模型重新规划");
        second.Snapshot.Facts[DToTFacts.IntentKind].StringValue.Should().Be("purpose");
    }

    [Fact]
    public async Task ResumeWithDefect_PassesToNormalFlow() {
        var probes = new FakeProbes { Hits = 2 };
        var first = await RunAsync(probes, "实现增量编译优化", null).ConfigureAwait(true);

        var second = await RunAsync(probes, "2", first.Snapshot).ConfigureAwait(true);

        second.Terminal.Should().Be(DToTTerminal.Pass);
        second.Snapshot.Facts[DToTFacts.IntentKind].StringValue.Should().Be("defect");
    }

    [Fact]
    public async Task UnparseableAnswers_SuspendTwiceThenDefaultToPurpose() {
        var probes = new FakeProbes { Hits = 2 };
        var first = await RunAsync(probes, "实现增量编译优化", null).ConfigureAwait(true);
        first.Terminal.Should().Be(DToTTerminal.Suspended);

        var second = await RunAsync(probes, "我不知道", first.Snapshot).ConfigureAwait(true);
        second.Terminal.Should().Be(DToTTerminal.Suspended);
        second.SuspendNodeId.Should().Be(DToTNodes.ClarifyFallback);
        second.OutputText.Should().Contain("未能识别");

        var third = await RunAsync(probes, "还是不知道", second.Snapshot).ConfigureAwait(true);
        third.Terminal.Should().Be(DToTTerminal.ShortCircuitEcho, "追问上限用尽后按 purpose 处理");
    }

    [Fact]
    public async Task MissingEvidence_RetriesHistoryOnlyOnce() {
        var probes = new FakeProbes { Hits = 2, IncludeRefs = false, Verdict = CompletionVerdict.Absent };

        var result = await RunAsync(probes, "实现增量编译优化", null).ConfigureAwait(true);

        probes.HistoryCalls.Should().Be(2, "回边全局只允许 1 次");
        result.Terminal.Should().BeOneOf(DToTTerminal.FailOpen, DToTTerminal.Pass);
    }
}
