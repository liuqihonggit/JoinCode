namespace Core.Tests.Query.Gate;

/// <summary>
/// TASK382 / ADR 0261 审核鱼群规格测试 — 档位节点集合、只读校验、参数与自然语言档位识别。
/// </summary>
public sealed class ReviewSchoolSpecTests {
    private static List<ReviewSwarmNodeCandidate> CodeThreeNodes() => [
        new("correctness", "verification", false, false),
        new("contract", "verification", false, false),
        new("tests", "verification", false, false),
    ];

    [Fact]
    public void RequiredNodeIds_ThreeFishAndOneFish_MatchStandard() {
        ReviewSchoolSpec.RequiredNodeIds(ReviewStandard.Code, ReviewerMode.ThreeFish).Should().Equal("correctness", "contract", "tests");
        ReviewSchoolSpec.RequiredNodeIds(ReviewStandard.Security, ReviewerMode.ThreeFish).Should().Equal("authz", "input", "secrets");
        ReviewSchoolSpec.RequiredNodeIds(ReviewStandard.Code, ReviewerMode.OneFish).Should().Equal("goldfish");
        ReviewSchoolSpec.RequiredNodeIds(ReviewStandard.Security, ReviewerMode.OneFish).Should().Equal("goldfish");
    }

    [Fact]
    public void ValidateSubmission_AcceptsExactThreeFish_AndRejectsWrongCount() {
        ReviewSchoolSpec.ValidateSubmission(ReviewStandard.Code, ReviewerMode.ThreeFish, CodeThreeNodes(), false, out var okReason).Should().BeTrue();
        okReason.Should().BeNull();

        var oneNode = new List<ReviewSwarmNodeCandidate> { new("goldfish", "verification", false, false) };
        ReviewSchoolSpec.ValidateSubmission(ReviewStandard.Code, ReviewerMode.ThreeFish, oneNode, false, out var reason).Should().BeFalse();
        reason.Should().Contain("3 条金鱼");
    }

    [Fact]
    public void ValidateSubmission_OneFish_RequiresSingleGoldfishNode() {
        var oneNode = new List<ReviewSwarmNodeCandidate> { new("goldfish", "verification", false, false) };
        ReviewSchoolSpec.ValidateSubmission(ReviewStandard.Security, ReviewerMode.OneFish, oneNode, false, out _).Should().BeTrue();

        ReviewSchoolSpec.ValidateSubmission(ReviewStandard.Security, ReviewerMode.OneFish, CodeThreeNodes(), false, out var reason).Should().BeFalse();
        reason.Should().Contain("1 条金鱼");
    }

    [Fact]
    public void ValidateSubmission_RejectsWrongVariantDependencyAndWriteBoundary() {
        var wrongVariant = CodeThreeNodes();
        wrongVariant[0] = wrongVariant[0] with { Variant = "code" };
        ReviewSchoolSpec.ValidateSubmission(ReviewStandard.Code, ReviewerMode.ThreeFish, wrongVariant, false, out var variantReason).Should().BeFalse();
        variantReason.Should().Contain("variant 必须是 verification");

        var withDependency = CodeThreeNodes();
        withDependency[1] = withDependency[1] with { HasDependsOn = true };
        ReviewSchoolSpec.ValidateSubmission(ReviewStandard.Code, ReviewerMode.ThreeFish, withDependency, false, out var depReason).Should().BeFalse();
        depReason.Should().Contain("depends_on");

        var withWritePath = CodeThreeNodes();
        withWritePath[2] = withWritePath[2] with { HasNodeAllowedPaths = true };
        ReviewSchoolSpec.ValidateSubmission(ReviewStandard.Code, ReviewerMode.ThreeFish, withWritePath, false, out var nodePathReason).Should().BeFalse();
        nodePathReason.Should().Contain("allowed_paths");

        ReviewSchoolSpec.ValidateSubmission(ReviewStandard.Code, ReviewerMode.ThreeFish, CodeThreeNodes(), true, out var boundaryReason).Should().BeFalse();
        boundaryReason.Should().Contain("boundaries.allowed_paths");
    }

    [Fact]
    public void TryParseFishCount_AcceptsOnly3Or1() {
        ReviewSchoolSpec.TryParseFishCount("3", out var three).Should().BeTrue();
        three.Should().Be(ReviewerMode.ThreeFish);
        ReviewSchoolSpec.TryParseFishCount("1", out var one).Should().BeTrue();
        one.Should().Be(ReviewerMode.OneFish);
        ReviewSchoolSpec.TryParseFishCount("2", out _).Should().BeFalse();
        ReviewSchoolSpec.TryParseFishCount("", out _).Should().BeFalse();
    }

    [Fact]
    public void TryDetectModeFromText_MapsGoldfishWordsToMode() {
        ReviewSchoolSpec.TryDetectModeFromText("用一条金鱼审这个 PR", out var one).Should().BeTrue();
        one.Should().Be(ReviewerMode.OneFish);
        ReviewSchoolSpec.TryDetectModeFromText("三条金鱼全量审", out var three).Should().BeTrue();
        three.Should().Be(ReviewerMode.ThreeFish);
        ReviewSchoolSpec.TryDetectModeFromText("普通提问", out _).Should().BeFalse();
    }

    [Fact]
    public void BuildSeedPrompt_ContainsModeAndFishNodes() {
        var seed = ReviewSchoolSpec.BuildSeedPrompt(ReviewStandard.Code, ReviewerMode.OneFish, "PR #123");

        seed.Should().Contain("1fish");
        seed.Should().Contain("goldfish");
        seed.Should().Contain("PR #123");
        seed.Should().Contain("swarm_spawn");
    }
}