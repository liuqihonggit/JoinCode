namespace Core.Tests.Query.DToT;

/// <summary>
/// 状态机图加载/校验 — 内嵌 yml 可加载 + 五条校验规则各自红测试（DSG055 §8.2/§8.7）。
/// </summary>
[Collection("DToT-Env")]
public sealed class DToTGraphLoaderTests {
    private const string ValidGraph = """
        id: t
        version: 1
        entry: a
        budget: { total_ms: 100, max_llm_calls: 1, max_turns_at_s3: 1 }
        nodes:
          - id: a
            kind: deterministic
            handler: receive
            outputs: [x]
            transitions:
              - when: { fact: x, op: eq, value: "1" }
                to: b
          - id: b
            kind: deterministic
            handler: receive
            outputs: [y]
            transitions:
              - when: { fact: y, op: eq, value: "1" }
                to: __pass__
        """;

    [Fact]
    public async Task EmbeddedGraph_LoadsWithAllNodes() {
        await using var fileSystem = new IOFileSystem();
        var catalog = DToTGraphLoader.LoadConfigured(fileSystem);

        catalog.Graph.Entry.Should().Be("dtot.receive");
        catalog.Graph.Nodes.Should().HaveCount(8);
        catalog.Graph.Nodes.Keys.Should().BeEquivalentTo(new[] {
            "dtot.receive", "dtot.check.history", "dtot.verify.completion",
            "dtot.clarify.intent", "dtot.verify.defect", "dtot.clarify.fallback", "dtot.echo", "dtot.dispatch",
        });
        catalog.Graph.Budget.TotalMs.Should().Be(6000);
        catalog.Graph.Budget.MaxTurnsAtS3.Should().Be(2);
        catalog.Policy.MaxDirectionChanges.Should().Be(3);
        catalog.Policy.RequireRootCause.Should().BeTrue();
        catalog.Graph.Nodes.Values.Should().OnlyContain(node => DToTNodeHandlers.Names.Contains(node.Handler));
        catalog.Texts.Get("checklist_history").Should().Contain("{{verdict}}");
        catalog.Keywords.MaxKeywords.Should().Be(8);
    }

    [Fact]
    public void Rule0_UnknownHandler_Throws() {
        var act = () => DToTGraphLoader.ParseGraph(
            ValidGraph.Replace("handler: receive", "handler: no_such_handler", StringComparison.Ordinal), "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*DTOT-GRAPH-HANDLER*");
    }

    [Fact]
    public void Texts_Embedded_RendersClarifyWithoutLiteralConcat() {
        var texts = DToTTextCatalog.Parse("""
            id: t
            version: 1
            blocks:
              clarify_retry_prefix: |
                重试
              clarify_evidence_footer: "\n证据：{{evidence}}"
            """, "test");

        var rendered = DToTTextComposer.Clarify(
            texts,
            new Dictionary<string, FactValue>(StringComparer.Ordinal) { [DToTFacts.HistoryEvidence] = FactValue.FromString("E") },
            "问题",
            retry: true);

        rendered.Should().Be("重试\n\n问题\n证据：E");
    }

    [Fact]
    public void Keywords_Embedded_CoversIntentChoices() {
        var keywords = DToTKeywordCatalog.Default;

        keywords.ChoicePrefixes["purpose"].Should().Be('1');
        keywords.ChoicePrefixes["defect"].Should().Be('2');
        keywords.ChoicePrefixes["requirement_change"].Should().Be('3');
        keywords.IntentPriority.Should().ContainInOrder("requirement_change", "defect", "purpose");
    }

    [Fact]
    public void ValidGraph_ParsesBudgetAndTransitions() {
        var graph = DToTGraphLoader.ParseGraph(ValidGraph, "test");

        graph.Id.Should().Be("t");
        graph.Budget.MaxLlmCalls.Should().Be(1);
        graph.Nodes["a"].Transitions.Should().ContainSingle();
        graph.Nodes["a"].Transitions[0].When.Op.Should().Be(PredicateOp.Eq);
        graph.Nodes["a"].Transitions[0].To.Should().Be("b");
    }

    [Fact]
    public void Rule1_MissingEntry_Throws() {
        var act = () => DToTGraphLoader.ParseGraph(ValidGraph.Replace("entry: a", "entry: zz", StringComparison.Ordinal), "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*DTOT-GRAPH-ENTRY*");
    }

    [Fact]
    public void Rule1_UnknownTarget_Throws() {
        var act = () => DToTGraphLoader.ParseGraph(ValidGraph.Replace("to: b", "to: nope", StringComparison.Ordinal), "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*DTOT-GRAPH-TARGET*");
    }

    [Fact]
    public void Rule2_UndeclaredFact_Throws() {
        var act = () => DToTGraphLoader.ParseGraph(ValidGraph.Replace("fact: x", "fact: zz", StringComparison.Ordinal), "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*DTOT-GRAPH-FACT*");
    }

    [Fact]
    public void Rule3_IncompleteEnumCoverage_Throws() {
        const string graph = """
            id: t
            version: 1
            entry: a
            budget: { total_ms: 100, max_llm_calls: 1, max_turns_at_s3: 1 }
            nodes:
              - id: a
                kind: deterministic
                handler: receive
                outputs: [task_signal]
                transitions:
                  - when: { fact: task_signal, op: eq, value: "task" }
                    to: __pass__
            """;

        var act = () => DToTGraphLoader.ParseGraph(graph, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*DTOT-GRAPH-ENUM*");
    }

    [Fact]
    public void Rule4_TwoBackEdges_Throws() {
        const string graph = """
            id: t
            version: 1
            entry: a
            budget: { total_ms: 100, max_llm_calls: 1, max_turns_at_s3: 1 }
            nodes:
              - id: a
                kind: deterministic
                handler: receive
                outputs: [x]
                transitions:
                  - when: { fact: x, op: exists }
                    to: b
              - id: b
                kind: deterministic
                handler: receive
                outputs: [x]
                transitions:
                  - when: { fact: x, op: exists }
                    to: a
              - id: c
                kind: deterministic
                handler: receive
                outputs: [x]
                transitions:
                  - when: { fact: x, op: exists }
                    to: d
              - id: d
                kind: deterministic
                handler: receive
                outputs: [x]
                transitions:
                  - when: { fact: x, op: exists }
                    to: c
            """;

        var act = () => DToTGraphLoader.ParseGraph(graph, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*DTOT-GRAPH-BACKEDGE*");
    }

    [Fact]
    public void UnknownKind_Throws() {
        var act = () => DToTGraphLoader.ParseGraph(ValidGraph.Replace("kind: deterministic", "kind: magic", StringComparison.Ordinal), "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*kind*");
    }

    [Fact]
    public void Policy_MissingSection_Throws() {
        var act = () => DToTPolicyLoader.Parse("id: p\nversion: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*direction_change*");
    }
}
