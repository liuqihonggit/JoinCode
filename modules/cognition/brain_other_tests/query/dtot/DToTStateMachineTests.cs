namespace Core.Tests.Query.DToT;

/// <summary>
/// D-ToT 状态机行为 — 确定性转移、S3 跨轮恢复、回边限次（DSG055 §8.4/§8.7）。
/// 探针全部用假实现，测试不触盘、不跑 git。
/// </summary>
[Collection("DToT-Env")]
public sealed class DToTStateMachineTests {
    private static readonly SessionId SessionId = SessionId.From("s-dtot");
    private static readonly DToTStateId StateId = DToTStateId.From("dtot_s-dtot");
    private const string Questions = "Q1 purpose / Q2 defect / Q3 requirement_change";

    private sealed class FakeProbes : IDToTProbeExecutor {
        public int Hits { get; init; }
        public bool IncludeRefs { get; init; } = true;
        public CompletionVerdict Verdict { get; init; } = CompletionVerdict.Fully;
        public int CodeHits { get; init; } = 2;
        public bool Throw { get; init; }
        public int HistoryCalls { get; private set; }
        public List<string> CodeProbeInputs { get; } = [];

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

        public Task<DToTCodeProbeResult> SearchCodeAsync(string description, CancellationToken ct) {
            CodeProbeInputs.Add(description);
            return Task.FromResult(new DToTCodeProbeResult(CodeHits, $"相关代码文件 {CodeHits} 个", CodeHits == 0 ? [] : ["modules/x/Foo.cs"]));
        }

        public Task<DToTCompletionProbeResult> VerifyCompletionAsync(string taskDescription, CancellationToken ct) {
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
        result.SuspendNodeId.Should().Be(NodeId.From("dtot.clarify.intent"));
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
    public async Task ResumeWithDefect_RunsCodeProbeAndEchoesEvidence() {
        var probes = new FakeProbes { Hits = 2, CodeHits = 3 };
        var first = await RunAsync(probes, "实现增量编译优化", null).ConfigureAwait(true);

        var second = await RunAsync(probes, "2 现有实现并发下计数丢更新", first.Snapshot).ConfigureAwait(true);

        second.Terminal.Should().Be(DToTTerminal.Pass);
        probes.CodeProbeInputs.Should().ContainSingle().Which.Should().Contain("计数丢更新", "2b 必须对缺陷描述做代码检索，而不是只追问");
        second.Snapshot.Facts[DToTFacts.DefectHits].IntValue.Should().Be(3);
        second.Snapshot.Facts[DToTFacts.EchoChecklist].StringValue.Should().Contain("缺陷/变更相关代码");
    }

    [Fact]
    public async Task SupplementaryInput_CarriesPreviousTaskAndEvidence() {
        var probes = new FakeProbes { Hits = 0 };
        var snapshot = new DToTStateSnapshot(
            SessionId,
            StateId,
            NodeId.From("dtot.echo"),
            new Dictionary<string, FactValue>(StringComparer.Ordinal) { [DToTFacts.TaskDescription] = FactValue.FromString("实现增量编译优化") },
            [],
            [],
            0,
            DateTimeOffset.UtcNow);

        var result = await RunAsync(probes, "把刚才那个加上吧", snapshot).ConfigureAwait(true);

        result.Terminal.Should().Be(DToTTerminal.Pass);
        var task = result.Snapshot.Facts[DToTFacts.TaskDescription].StringValue;
        task.Should().StartWith("实现增量编译优化");
        task.Should().Contain("补充要求: 把刚才那个加上吧");
        result.Snapshot.Facts[DToTFacts.TaskSignal].StringValue.Should().Be("task", "承接句不含动词也按任务处理");
        probes.HistoryCalls.Should().Be(1, "补充要求仍走 S1，但基于合并后的任务描述");
    }

    [Fact]
    public async Task StaleSnapshot_NonTaskInputIsNotTreatedAsSupplement() {
        var probes = new FakeProbes { Hits = 0 };
        var snapshot = new DToTStateSnapshot(
            SessionId,
            StateId,
            NodeId.From("dtot.echo"),
            new Dictionary<string, FactValue>(StringComparer.Ordinal) { [DToTFacts.TaskDescription] = FactValue.FromString("实现增量编译优化") },
            [],
            [],
            0,
            DateTimeOffset.UtcNow.AddHours(-2));

        var result = await RunAsync(probes, "把刚才那个加上吧", snapshot).ConfigureAwait(true);

        result.Snapshot.Facts[DToTFacts.TaskDescription].StringValue.Should().Be("把刚才那个加上吧");
        probes.HistoryCalls.Should().Be(0, "过期快照 + 非任务输入按 non_task 放行");
    }

    [Theory]
    [InlineData("① 继续上述目标")]
    [InlineData("继续上述目标")]
    [InlineData("② 换一个目标")]
    [InlineData("③ 暂不处理")]
    public async Task DirectionChoiceWithFreshSnapshot_PassesWithoutBecomingSupplement(string input) {
        var probes = new FakeProbes { Hits = 0 };
        var snapshot = new DToTStateSnapshot(
            SessionId,
            StateId,
            NodeId.From("dtot.dispatch"),
            new Dictionary<string, FactValue>(StringComparer.Ordinal) { [DToTFacts.TaskDescription] = FactValue.FromString("实现增量编译优化") },
            [],
            [],
            0,
            DateTimeOffset.UtcNow);

        var result = await RunAsync(probes, input, snapshot).ConfigureAwait(true);

        result.Terminal.Should().Be(DToTTerminal.Pass, "方向确认必须放行给主模型，而不是走 D-ToT 前置检查");
        result.Snapshot.Facts[DToTFacts.TaskDescription].StringValue.Should().Be("实现增量编译优化",
            "方向确认不是补充要求，不得把它拼进上一轮任务描述");
        result.Snapshot.S3Turns.Should().Be(0);
        probes.HistoryCalls.Should().Be(0, "方向确认不触发历史/代码探针");
    }

    [Fact]
    public async Task DirectionChoiceWhileS3Suspended_ClearsClarifyResumeState() {
        var probes = new FakeProbes { Hits = 2 };
        var first = await RunAsync(probes, "实现增量编译优化", null).ConfigureAwait(true);
        first.Terminal.Should().Be(DToTTerminal.Suspended);

        var second = await RunAsync(probes, "① 继续上述目标", first.Snapshot).ConfigureAwait(true);

        second.Terminal.Should().Be(DToTTerminal.Pass);
        second.Snapshot.S3Turns.Should().Be(0, "放弃 S3 追问后不得在下一轮继续按 S3 答案解析");
        second.Snapshot.CurrentNodeId.Should().NotBe(NodeId.From("dtot.clarify.intent"));
        second.Snapshot.Facts[DToTFacts.TaskDescription].StringValue.Should().Be("实现增量编译优化");
        probes.HistoryCalls.Should().Be(1, "第二轮方向确认不再重跑探针");
    }

    [Fact]
    public async Task UnparseableAnswers_SuspendTwiceThenDefaultToPurpose() {
        var probes = new FakeProbes { Hits = 2 };
        var first = await RunAsync(probes, "实现增量编译优化", null).ConfigureAwait(true);
        first.Terminal.Should().Be(DToTTerminal.Suspended);

        var second = await RunAsync(probes, "我不知道", first.Snapshot).ConfigureAwait(true);
        second.Terminal.Should().Be(DToTTerminal.Suspended);
        second.SuspendNodeId.Should().Be(NodeId.From("dtot.clarify.fallback"));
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
