namespace Core.Tests.Query.Perception;

/// <summary>后台任务统一感知源（DSG078 §9 万物皆后台）— 主动查看入口、运行推荐、失联必达与台账闭环。</summary>
public sealed class BackgroundPerceptionSourceTests {
    [Fact]
    public async Task Collect_RunningHandles_CarriesInspectHint_EvaluationAndStableRecommendation() {
        var digest = new FakeDigest(new BackgroundPerceptionSnapshot([
            new RunningHandle("local_bash_9c8d", "dotnet build", "12s", 1) {
                InspectHint = "shell_background_list / shell_background_output",
            },
            new RunningHandle("agent-sub01", "调研竞品", "3m05s", 1) {
                InspectHint = "agent_list / agent_status",
            },
        ], []));
        var source = new BackgroundPerceptionSource(digest, recommendationsEnabled: true);

        var first = await source.CollectAsync();
        var second = await source.CollectAsync();

        first.Handles.Should().HaveCount(2);
        first.Handles[0].InspectHint.Should().Be("shell_background_list / shell_background_output");
        first.Evaluations.Should().ContainSingle(e => e.RuleId == PerceptionRuleIds.BackgroundTasksActive
            && e.Status == PerceptionConditionStatus.Met && e.Eligible && e.SubjectKey == "background");
        var evt = first.Events.Should().ContainSingle().Subject;
        evt.Severity.Should().Be(PerceptionEventSeverity.Advisory);
        evt.Recommendation.Should().NotBeNull();
        var rec = evt.Recommendation ?? throw new InvalidOperationException("推荐事件必须携带结构化推荐");
        rec.RuleId.Should().Be(PerceptionRuleIds.BackgroundTasksActive);
        rec.Options.Select(o => o.OptionId.Value).Should().BeEquivalentTo([
            PerceptionOptionIds.BackgroundInspect, PerceptionOptionIds.BackgroundWait, PerceptionOptionIds.BackgroundContinue]);
        evt.Text.Should().Contain("2 项");
        rec.Body.Should().Contain("主动查看入口").And.Contain("shell_background_list");
        second.Events.Should().ContainSingle(e => e.EventId == evt.EventId);
        var secondRec = second.Events.Single(e => e.EventId == evt.EventId).Recommendation
            ?? throw new InvalidOperationException("重复事件必须携带推荐");
        secondRec.RecommendationId.Should().Be(rec.RecommendationId);
    }

    [Fact]
    public async Task Collect_RecommendationsDisabled_KeepsHandlesAndSuppressedEvaluation() {
        var digest = new FakeDigest(new BackgroundPerceptionSnapshot([
            new RunningHandle("tooltask-a1", "web_search", "40s", 1) {
                InspectHint = "tool_task_list / tool_task_output",
            },
        ], []));
        var source = new BackgroundPerceptionSource(digest, recommendationsEnabled: false);

        var result = await source.CollectAsync();

        result.Handles.Should().ContainSingle();
        result.Events.Should().BeEmpty();
        result.Evaluations.Should().ContainSingle(e => e.RuleId == PerceptionRuleIds.BackgroundTasksActive
            && e.Status == PerceptionConditionStatus.Met && e.Eligible
            && e.SuppressedReason == "recommendations-disabled");
    }

    [Fact]
    public async Task Collect_NoRunning_RecordsNotMetEvaluation() {
        var source = new BackgroundPerceptionSource(new FakeDigest(new BackgroundPerceptionSnapshot([], [])), recommendationsEnabled: true);

        var result = await source.CollectAsync();

        result.Handles.Should().BeEmpty();
        result.Events.Should().BeEmpty();
        result.Evaluations.Should().ContainSingle(e => e.RuleId == PerceptionRuleIds.BackgroundTasksActive
            && e.Status == PerceptionConditionStatus.NotMet && !e.Eligible);
    }

    [Fact]
    public async Task LostHandle_EmitsMustDeliverRecommendation_AndRecordsDecisionExecutionLedger() {
        var digest = new FakeDigest(new BackgroundPerceptionSnapshot([], [
            new BackgroundLostHandle("PID 4242", "等 CI", "powershell Start-Sleep"),
        ]));
        var source = new BackgroundPerceptionSource(digest, recommendationsEnabled: true);
        var ledger = new FakeLedger();
        var session = new PerceptionSession([source], backgroundAlreadyInjected: true,
            perceptionLedger: ledger, sessionId: SessionId.From("session-bg"), queryId: QueryId.From("query-bg"),
            recommendationProtocolEnabled: true);

        var text = session.Consume(await session.CollectAsync());

        text.Should().Contain("background.task_lost").And.Contain("background_restart").And.Contain("PERCEPTION_DECISION:");
        var recId = ledger.Entries.Single(e => e.Type == "delivered").RecommendationId;
        session.ObserveModelOutput($"PERCEPTION_DECISION: rec={recId}; choice=background_inspect");
        session.ObserveToolCallStarted("shell_background_list");
        session.ObserveToolCallCompleted("shell_background_list", succeeded: true);
        session.FlushForEnd();
        await session.CollectAsync();

        ledger.Entries.Should().Contain(e => e.Type == "evaluation" && e.RuleId == PerceptionRuleIds.BackgroundTaskLost
            && e.Status == "met" && e.SubjectKey == "PID 4242");
        ledger.Entries.Should().Contain(e => e.Type == "decision" && e.Status == "chosen"
            && e.OptionId.Value == PerceptionOptionIds.BackgroundInspect);
        ledger.Entries.Should().Contain(e => e.Type == "execution" && e.Status == "succeeded"
            && e.OptionId.Value == PerceptionOptionIds.BackgroundInspect && e.Detail.Contains("shell_background_list"));
    }

    [Fact]
    public async Task MissingDigest_ReturnsUnavailableNotSilentEmpty() {
        var source = new BackgroundPerceptionSource(digest: null, recommendationsEnabled: true);

        var result = await source.CollectAsync();

        result.Unavailable.Should().BeTrue("缺少摘要服务必须显式降级，不能伪装成没有后台任务");
    }

    [Fact]
    public async Task DiSources_FiltersBackgroundSourceOwnedByExplicitProvider() {
        IPerceptionSource[] registered = [
            new BackgroundPerceptionSource(digest: null),
            new StubSource("hook", PerceptionSourceKind.Hook),
        ];
        var request = new PerceptionRuntimeRequest {
            QueryContext = new QueryMiddlewareContext {
                UserInput = "test",
                ChatHistory = new MessageList(),
                Config = new QueryEngineConfig(),
                Kernel = new Mock<IChatClient>().Object,
                ToolRegistry = new Mock<IToolRegistry>().Object,
            },
            ServiceProvider = new FixedServiceProvider(registered),
            ResolveSessionId = static _ => null,
            StartBackgroundInstalls = static (_, _, _, _) => [],
            CreateWatchdogRecovery = static _ => null,
        };

        var sources = await DiPerceptionProvider.CreateAsync(request, CancellationToken.None);

        sources.Should().ContainSingle().Which.Kind.Should().Be(PerceptionSourceKind.Hook);
    }

    private sealed class FixedServiceProvider(IEnumerable<IPerceptionSource> sources) : IServiceProvider {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IEnumerable<IPerceptionSource>) ? sources : null;
    }

    private sealed class StubSource(string name, PerceptionSourceKind kind) : IPerceptionSource {
        public string Name => name;
        public PerceptionSourceKind Kind => kind;
        public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PerceptionSourceResult());
    }

    private sealed class FakeDigest(BackgroundPerceptionSnapshot snapshot) : IBackgroundStatusDigest {
        public Task<string?> BuildDigestAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<bool> HasRunningHandleAsync(CancellationToken cancellationToken = default) => Task.FromResult(snapshot.Running.Count > 0);
        public Task<AwaitHandleCheck> CheckAwaitHandlesAsync(string? evidence, string? note, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AwaitHandleCheck(snapshot.Running.Count > 0, [], [], []));
        public Task<IReadOnlySet<string>?> GetRunningHandlesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<string>?>(new HashSet<string>(snapshot.Running.Select(h => h.Handle), StringComparer.OrdinalIgnoreCase));
        public Task<BackgroundPerceptionSnapshot> CollectPerceptionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(snapshot);
    }

    private sealed class FakeLedger : IPerceptionLedger {
        public List<PerceptionLedgerEntry> Entries { get; } = [];
        public void Append(PerceptionLedgerEntry entry) => Entries.Add(entry);
    }
}