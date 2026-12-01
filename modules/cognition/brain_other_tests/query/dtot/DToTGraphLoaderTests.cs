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
            outputs: [x]
            transitions:
              - when: { fact: x, op: eq, value: "1" }
                to: b
          - id: b
            kind: deterministic
            outputs: [y]
            transitions:
              - when: { fact: y, op: eq, value: "1" }
                to: __pass__
        """;

    [Fact]
    public async Task EmbeddedGraph_LoadsWithAllNodes() {
        await using var fileSystem = new IOFileSystem();
        var catalog = DToTGraphLoader.LoadConfigured(fileSystem);

        catalog.Graph.Entry.Should().Be(DToTNodes.Receive);
        catalog.Graph.Nodes.Should().HaveCount(8);
        catalog.Graph.Nodes.Keys.Should().BeEquivalentTo(new[] {
            DToTNodes.Receive, DToTNodes.CheckHistory, DToTNodes.VerifyCompletion,
            DToTNodes.ClarifyIntent, DToTNodes.VerifyDefect, DToTNodes.ClarifyFallback, DToTNodes.Echo, DToTNodes.Dispatch,
        });
        catalog.Graph.Budget.TotalMs.Should().Be(6000);
        catalog.Graph.Budget.MaxTurnsAtS3.Should().Be(2);
        catalog.Policy.MaxDirectionChanges.Should().Be(3);
        catalog.Policy.RequireRootCause.Should().BeTrue();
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
                outputs: [x]
                transitions:
                  - when: { fact: x, op: exists }
                    to: b
              - id: b
                kind: deterministic
                outputs: [x]
                transitions:
                  - when: { fact: x, op: exists }
                    to: a
              - id: c
                kind: deterministic
                outputs: [x]
                transitions:
                  - when: { fact: x, op: exists }
                    to: d
              - id: d
                kind: deterministic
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
