namespace Core.Tests.Query.Perception;

/// <summary>感知推荐、决策协议、执行观察与台账（DSG078）。</summary>
public sealed class PerceptionRecommendationTests {
    private const string RecId = "rec-conflict-test";

    [Fact]
    public async Task Recommendation_RendersOptions_AndRecordsEvaluationAndDelivered() {
        var ledger = new FakeLedger();
        var session = CreateSession(ledger);
        var snapshot = await session.CollectAsync();

        var text = session.Consume(snapshot);

        text.Should().Contain("推荐ID: rec-conflict-test");
        text.Should().Contain("inspect_diff");
        text.Should().Contain("PERCEPTION_DECISION:");
        ledger.Entries.Should().Contain(e => e.Type == "evaluation" && e.RecommendationId.Value == RecId && e.Status == "met");
        ledger.Entries.Should().Contain(e => e.Type == "delivered" && e.RecommendationId.Value == RecId && e.Delivered);
    }

    [Fact]
    public async Task ChosenDecision_AndToolCall_RecordsExecutionSucceeded() {
        var ledger = new FakeLedger();
        var session = CreateSession(ledger);
        session.Consume(await session.CollectAsync());

        session.ObserveModelOutput("先看差异\nPERCEPTION_DECISION: rec=rec-conflict-test; choice=inspect_diff; note=ok");
        session.ObserveToolCallStarted("git diff");
        session.ObserveToolCallCompleted("git diff", succeeded: true);
        session.FlushForEnd();
        await session.CollectAsync();

        ledger.Entries.Should().Contain(e => e.Type == "decision" && e.Status == "chosen" && e.OptionId.Value == "inspect_diff");
        ledger.Entries.Should().Contain(e => e.Type == "execution" && e.Status == "succeeded" && e.OptionId.Value == "inspect_diff" && e.Detail.Contains("git diff"));
    }

    [Fact]
    public async Task IgnoreDecision_RecordsIgnoredAndNotExecuted() {
        var ledger = new FakeLedger();
        var session = CreateSession(ledger);
        session.Consume(await session.CollectAsync());

        session.ObserveModelOutput("PERCEPTION_DECISION: rec=rec-conflict-test; choice=ignore");
        session.FlushForEnd();
        await session.CollectAsync();

        ledger.Entries.Should().Contain(e => e.Type == "decision" && e.Status == "ignored");
        ledger.Entries.Should().Contain(e => e.Type == "execution" && e.Status == "not-executed" && e.ReasonCode == "ignored");
    }

    [Fact]
    public async Task InvalidOption_RecordsInvalid_AndDoesNotExecute() {
        var ledger = new FakeLedger();
        var session = CreateSession(ledger);
        session.Consume(await session.CollectAsync());

        session.ObserveModelOutput("PERCEPTION_DECISION: rec=rec-conflict-test; choice=delete_everything");
        session.FlushForEnd();
        await session.CollectAsync();

        ledger.Entries.Should().Contain(e => e.Type == "decision" && e.Status == "invalid" && e.ReasonCode == "invalid-option");
        ledger.Entries.Should().NotContain(e => e.Type == "decision" && e.Status == "chosen");
    }

    [Fact]
    public async Task MissingDecision_FinalizesAsNoDecisionAndNotExecuted() {
        var ledger = new FakeLedger();
        var session = CreateSession(ledger);
        session.Consume(await session.CollectAsync());

        session.FlushForEnd();
        await session.CollectAsync();

        ledger.Entries.Should().Contain(e => e.Type == "decision" && e.Status == "no-decision" && e.ReasonCode == "model-did-not-decide");
        ledger.Entries.Should().Contain(e => e.Type == "execution" && e.Status == "not-executed" && e.ReasonCode == "no-decision");
    }

    [Theory]
    [InlineData("普通正文\nPERCEPTION_DECISION: rec=r1; choice=ignore\n结尾", true, false, "普通正文\nPERCEPTION_DECISION: rec=r1; choice=ignore\n结尾")]
    [InlineData("普通正文\nSITUATION_INTENT: relevant=yes\n结尾", false, false, "普通正文\nSITUATION_INTENT: relevant=yes\n结尾")]
    [InlineData("普通正文\nSITUATION_INTENT: relevant=yes\n结尾", true, false, "普通正文\n结尾")]
    [InlineData("普通正文\nPERCEPTION_DECISION: rec=r1; choice=ignore\n结尾", true, true, "普通正文\n结尾")]
    public void Strip_OnlyStripsEnabledProtocolLines(string input, bool situationEnabled, bool decisionEnabled, string expected) {
        SituationIntentProtocolFilter.Strip(input, situationEnabled, decisionEnabled).Should().Be(expected);
    }

    [Fact]
    public void Ledger_AppendAndRead_RoundTripsJsonl() {
        var root = "/ledger";
        var fs = new IO.FileSystem.InMemoryFileSystem();
        var ledger = new PerceptionLedger(root, fs, SessionId.From("session-1"), QueryId.From("query-1"));

        ledger.Append(new PerceptionLedgerEntry {
            Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Decision),
            SessionId = SessionId.From("session-1"),
            QueryId = QueryId.From("query-1"),
            RecommendationId = RecommendationId.From(RecId),
            RuleId = "git_worktree_overlap",
            Status = "chosen",
            OptionId = OptionId.From("inspect_diff"),
        });

        var entries = PerceptionLedger.ReadAll(root, fs);
        entries.Should().ContainSingle();
        entries[0].Type.Should().Be("decision");
        entries[0].OptionId.Value.Should().Be("inspect_diff");
        entries[0].Timestamp.Should().NotBeNullOrWhiteSpace();
    }

    private static PerceptionSession CreateSession(FakeLedger ledger) {
        var source = new RecommendationSource();
        return new PerceptionSession(
            [source], backgroundAlreadyInjected: false,
            perceptionLedger: ledger, sessionId: SessionId.From("session-test"), queryId: QueryId.From("query-test"),
            recommendationProtocolEnabled: true);
    }

    private sealed class FakeLedger : IPerceptionLedger {
        public List<PerceptionLedgerEntry> Entries { get; } = [];
        public void Append(PerceptionLedgerEntry entry) => Entries.Add(entry);
    }

    private sealed class RecommendationSource : IPerceptionSource {
        public string Name => "recommendation-stub";
        public PerceptionSourceKind Kind => PerceptionSourceKind.System;
        public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PerceptionSourceResult {
                Events = [new PerceptionEvent {
                    EventId = "env-bootstrap:test",
                    Kind = PerceptionSourceKind.System,
                    Severity = PerceptionEventSeverity.MustNotify,
                    Text = "Git 工作区与其他分支重叠",
                    Recommendation = new PerceptionRecommendation {
                        RecommendationId = RecommendationId.From(RecId),
                        RuleId = "git_worktree_overlap",
                        RuleVersion = "1",
                        Title = "Git 工作区冲突",
                        Body = "当前分支与其他分支存在重叠文件",
                        Options = [
                            new PerceptionOption(OptionId.From("inspect_diff"), "查看差异"),
                            new PerceptionOption(OptionId.From("stash_local"), "暂存本地修改", "中风险", PerceptionOptionRisk.Mutating),
                        ],
                        DefaultOptionId = OptionId.From("inspect_diff"),
                        AllowIgnore = true,
                        RequireDecision = true,
                    },
                }],
            });
    }
}