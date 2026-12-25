namespace JoinCode.Agents.Tests.Swarm;

/// <summary>蜂群节点 DAG 校验器与路径边界匹配器测试 — 守 B1 确定性准入的 fail-closed 行为。</summary>
public sealed class SwarmDagValidatorTests {
    private static AtomicTaskSpec Spec(params BeeNodeSpec[] nodes) => new() {
        Batch = 1,
        ScopeItems = ["实现蜂群批次准入校验"],
        Boundaries = new SwarmBoundaries {
            AllowedPaths = ["modules/storage/clock/goal/**", "resources/tools/**"],
            ForbiddenPaths = ["docs/**"],
            Project = "modules/storage/clock/Clock.csproj",
        },
        AcceptanceItems = ["构建 0 错误", "单测全过"],
        Nodes = [.. nodes],
    };

    private static BeeNodeSpec Node(string id, string variant = "code", params string[] dependsOn) => new() {
        Id = id,
        Objective = $"objective-{id}",
        Verification = $"verify-{id}",
        Variant = variant,
        DependsOn = [.. dependsOn],
    };

    [Fact]
    public void Validate_ValidChainSpec_Passes() {
        var spec = Spec(Node("core", "code"), Node("tests", "code", "core"));

        var result = SwarmDagValidator.Validate(spec);

        Assert.True(result.IsValid, result.ErrorSummary);
    }

    [Fact]
    public void Validate_EmptyNodes_Fails() {
        var result = SwarmDagValidator.Validate(Spec());

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "empty_nodes");
    }

    [Fact]
    public void Validate_TooManyNodes_Fails() {
        var nodes = Enumerable.Range(0, 7).Select(i => Node($"n{i}", dependsOn: i == 0 ? [] : [$"n{i - 1}"])).ToArray();

        var result = SwarmDagValidator.Validate(Spec(nodes));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "too_many_nodes");
    }

    [Fact]
    public void Validate_DuplicateId_Fails() {
        var result = SwarmDagValidator.Validate(Spec(Node("core"), Node("core", dependsOn: "core")));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "duplicate_node_id");
    }

    [Theory]
    [InlineData("")]
    [InlineData("Core")]
    [InlineData("bad_id")]
    [InlineData("-bad")]
    [InlineData("bad--id")]
    public void Validate_InvalidNodeId_Fails(string id) {
        var node = Node(id);

        var result = SwarmDagValidator.Validate(Spec(node));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "invalid_node_id");
    }

    [Fact]
    public void Validate_MissingDependency_Fails() {
        var result = SwarmDagValidator.Validate(Spec(Node("core", dependsOn: "ghost")));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "missing_dependency");
    }

    [Fact]
    public void Validate_SelfDependency_Fails() {
        var result = SwarmDagValidator.Validate(Spec(Node("core", dependsOn: "core")));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "self_dependency");
    }

    [Fact]
    public void Validate_Cycle_Fails() {
        var result = SwarmDagValidator.Validate(Spec(Node("a", dependsOn: "b"), Node("b", dependsOn: "a")));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "cycle");
    }

    [Fact]
    public void Validate_EmptyAcceptanceItems_Fails() {
        var spec = new AtomicTaskSpec {
            Batch = 1,
            ScopeItems = ["scope"],
            Boundaries = new SwarmBoundaries { AllowedPaths = ["modules/**"] },
            AcceptanceItems = [],
            Nodes = [Node("core")],
        };

        var result = SwarmDagValidator.Validate(spec);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "empty_acceptance_items");
    }

    [Fact]
    public void Validate_EmptyObjectiveOrVerification_Fails() {
        var spec = Spec(new BeeNodeSpec { Id = "core", Objective = "", Verification = "", Variant = "code" });

        var result = SwarmDagValidator.Validate(spec);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "empty_objective");
        Assert.Contains(result.Errors, e => e.Code == "empty_verification");
    }

    [Fact]
    public void Validate_InvalidVariant_Fails() {
        var result = SwarmDagValidator.Validate(Spec(Node("core", "plan")));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "invalid_variant");
    }

    [Fact]
    public void Validate_ReadOnlySwarmWithoutAllowedPaths_Passes() {
        var spec = new AtomicTaskSpec {
            Batch = 1,
            ScopeItems = ["调研"],
            Boundaries = new SwarmBoundaries(),
            AcceptanceItems = ["给出结论"],
            Nodes = [Node("scan", "search")],
        };

        var result = SwarmDagValidator.Validate(spec);

        Assert.True(result.IsValid, result.ErrorSummary);
    }

    [Fact]
    public void Validate_IndependentWriteNodesWithoutPaths_Fails() {
        var result = SwarmDagValidator.Validate(Spec(Node("a"), Node("b")));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "parallel_write_paths_required");
    }

    private static BeeNodeSpec NodeWithPaths(string id, params string[] allowedPaths) => new() {
        Id = id,
        Objective = $"objective-{id}",
        Verification = $"verify-{id}",
        Variant = "code",
        AllowedPaths = [.. allowedPaths],
    };

    [Fact]
    public void Validate_IndependentWriteNodesOverlap_Fails() {
        var result = SwarmDagValidator.Validate(Spec(
            NodeWithPaths("a", "modules/storage/clock/goal/**"),
            NodeWithPaths("b", "modules/storage/clock/goal/core/**")));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "parallel_write_paths_overlap");
    }

    [Fact]
    public void Validate_IndependentWriteNodesDisjoint_Passes() {
        var result = SwarmDagValidator.Validate(Spec(
            NodeWithPaths("a", "modules/storage/clock/goal/**"),
            NodeWithPaths("b", "resources/tools/**")));

        Assert.True(result.IsValid, result.ErrorSummary);
    }

    [Fact]
    public void Validate_NodePathOutsideBoundary_Fails() {
        var result = SwarmDagValidator.Validate(Spec(NodeWithPaths("a", "modules/llm/**")));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "node_path_out_of_boundary");
    }

    [Fact]
    public void Validate_AllowedForbiddenOverlap_Fails() {
        var spec = new AtomicTaskSpec {
            Batch = 1,
            ScopeItems = ["s"],
            Boundaries = new SwarmBoundaries {
                AllowedPaths = ["modules/**"],
                ForbiddenPaths = ["modules/llm/**"],
            },
            AcceptanceItems = ["a"],
            Nodes = [Node("core")],
        };

        var result = SwarmDagValidator.Validate(spec);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "allowed_forbidden_overlap");
    }

    [Theory]
    [InlineData("modules/storage/clock/goal/core/SwarmDagValidator.cs", true)]
    [InlineData("resources/tools/tool_permissions.yaml", true)]
    [InlineData("docs/proposed/design/DSG080.md", false)]
    [InlineData("modules/llm/agents_swarm/SwarmDagValidator.cs", false)]
    public void PathMatcher_AllowedAndForbidden(string path, bool expected) {
        var allowed = new[] { "modules/storage/clock/goal/**", "resources/tools/**" };
        var forbidden = new[] { "docs/**" };

        Assert.Equal(expected, SwarmPathMatcher.IsPathAllowed(path, allowed, forbidden));
    }

    [Fact]
    public void PathMatcher_ForbiddenOverridesAllowed() {
        Assert.False(SwarmPathMatcher.IsPathAllowed(
            "modules/llm/agents_swarm/Foo.cs",
            ["modules/**"],
            ["modules/llm/**"]));
    }

    [Theory]
    [InlineData("modules/storage/**", "modules/storage/clock/**", true)]
    [InlineData("modules/storage/clock/**", "modules/llm/**", false)]
    [InlineData("docs/a.md", "docs/b.md", false)]
    [InlineData("resources/**", "resources/tools/tool_permissions.yaml", true)]
    [InlineData("modules/a/*.cs", "modules/a/b/c.cs", false)]
    public void PathMatcher_PatternsOverlap(string a, string b, bool expected) {
        Assert.Equal(expected, SwarmPathMatcher.PatternsOverlap(a, b));
    }

    [Theory]
    [InlineData("modules/storage/clock/**", "modules/storage/**", true)]
    [InlineData("modules/llm/**", "modules/storage/**", false)]
    [InlineData("modules/storage/clock/Clock.csproj", "modules/storage/**", true)]
    public void PathMatcher_IsPatternCovered(string child, string parent, bool expected) {
        Assert.Equal(expected, SwarmPathMatcher.IsPatternCovered(child, parent));
    }
}