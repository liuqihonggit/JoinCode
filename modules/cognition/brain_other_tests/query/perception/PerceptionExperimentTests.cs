namespace Core.Tests.Query.Perception;

/// <summary>感知 A/B 实验分流、选项应用与报表（DSG078）。</summary>
public sealed class PerceptionExperimentTests {
    [Fact]
    public void Assign_IsDeterministic_AndProducesBothVariantsAcrossSessions() {
        var experiment = GetExperiment();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < 200; i++) {
            var sessionId = SessionId.From($"session-{i}");
            var first = PerceptionExperimentAssigner.Assign(experiment, sessionId);
            var second = PerceptionExperimentAssigner.Assign(experiment, sessionId);
            first.Id.Should().Be(second.Id);
            counts.TryGetValue(first.Id, out var current);
            counts[first.Id] = current + 1;
        }
        counts.GetValueOrDefault(PerceptionExperimentVariants.Control).Should().BeGreaterThan(30);
        counts.GetValueOrDefault(PerceptionExperimentVariants.Treatment).Should().BeGreaterThan(30);
    }

    [Fact]
    public void Apply_ReordersOptionsForTreatmentVariant() {
        var experiment = GetExperiment();
        var treatment = experiment.Variants.First(item => item.Id == PerceptionExperimentVariants.Treatment);
        var recommendation = PerceptionCatalog.Default.BuildRecommendation(
            PerceptionRuleIds.GitWorktreeOverlap, RecommendationId.From("rec-conflict-test"), "body");

        var applied = PerceptionExperimentAssigner.Apply(recommendation, experiment, treatment);

        applied.ExperimentId.Should().Be(ExperimentId.From(PerceptionExperimentIds.ConflictOptionOrder));
        applied.ExperimentVariant.Should().Be(PerceptionExperimentVariants.Treatment);
        applied.Options[0].OptionId.Should().Be(OptionId.From(PerceptionOptionIds.ContinueGuarded));
        applied.Options.Select(item => item.OptionId.Value).Should().BeEquivalentTo(recommendation.Options.Select(item => item.OptionId.Value));
    }

    [Fact]
    public async Task ExperimentFlow_RecordsAssignmentExposureDecisionExecution_AndBuildsReport() {
        var experiment = GetExperiment();
        var sessionId = Enumerable.Range(0, 500)
            .Select(index => SessionId.From($"exp-session-{index}"))
            .First(candidate => PerceptionExperimentAssigner.Assign(experiment, candidate).Id == PerceptionExperimentVariants.Treatment);
        var fs = new IO.FileSystem.InMemoryFileSystem();
        var ledger = new PerceptionLedger("/ledger", fs, sessionId, QueryId.From("query-1"));
        var session = new PerceptionSession(
            [new CatalogRecommendationSource()], backgroundAlreadyInjected: false,
            perceptionLedger: ledger, sessionId: sessionId, queryId: QueryId.From("query-1"),
            recommendationProtocolEnabled: true, experimentEnabled: true);

        var text = session.Consume(await session.CollectAsync());
        text.Should().Contain("continue_guarded");
        session.ObserveModelOutput("PERCEPTION_DECISION: rec=rec-conflict-test; choice=continue_guarded");
        session.ObserveToolCallStarted("git status");
        session.ObserveToolCallCompleted("git status", succeeded: true);
        session.FlushForEnd();
        await session.CollectAsync();

        var entries = PerceptionLedger.ReadAll("/ledger", fs);
        entries.Should().Contain(e => e.Type == "assignment" && e.Variant == PerceptionExperimentVariants.Treatment);
        entries.Should().Contain(e => e.Type == "exposure" && e.Status == "exposed");
        entries.Should().Contain(e => e.Type == "decision" && e.Status == "chosen" && e.OptionId.Value == "continue_guarded"
            && e.ExperimentId.Value == PerceptionExperimentIds.ConflictOptionOrder && e.Variant == PerceptionExperimentVariants.Treatment);
        entries.Should().Contain(e => e.Type == "execution" && e.Status == "succeeded" && e.OptionId.Value == "continue_guarded");

        var json = PerceptionExperimentReport.BuildJson("/ledger", ExperimentId.From(PerceptionExperimentIds.ConflictOptionOrder), fs);
        json.Should().Contain("\"experimentId\":\"conflict_option_order\"");
        json.Should().Contain("\"variant\":\"B\"");
        json.Should().Contain("\"chosen\":1");
        var textReport = PerceptionExperimentReport.BuildText("/ledger", ExperimentId.From(PerceptionExperimentIds.ConflictOptionOrder), fs);
        textReport.Should().Contain("变体 B");
        textReport.Should().Contain("选择=1");
    }

    private static PerceptionExperimentDescriptor GetExperiment() =>
        PerceptionCatalog.Default.FindExperimentForRule(PerceptionRuleIds.GitWorktreeOverlap)
        ?? throw new InvalidOperationException("git_worktree_overlap 实验未加载");

    private sealed class CatalogRecommendationSource : IPerceptionSource {
        public string Name => "catalog-recommendation-stub";
        public PerceptionSourceKind Kind => PerceptionSourceKind.System;
        public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
            var recommendation = PerceptionCatalog.Default.BuildRecommendation(
                PerceptionRuleIds.GitWorktreeOverlap, RecommendationId.From("rec-conflict-test"), "Git 工作区与其他分支重叠");
            return Task.FromResult(new PerceptionSourceResult {
                Events = [new PerceptionEvent {
                    EventId = "env-bootstrap:test",
                    Kind = PerceptionSourceKind.System,
                    Severity = PerceptionEventSeverity.MustNotify,
                    Text = recommendation.Body,
                    Recommendation = recommendation,
                }],
            });
        }
    }
}