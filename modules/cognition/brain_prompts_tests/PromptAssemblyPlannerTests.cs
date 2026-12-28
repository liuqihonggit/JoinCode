namespace Core.Tests.Prompts;

public class PromptAssemblyPlannerTests {
    [Fact]
    public void DefaultPlan_ReturnsSectionsUnchanged() {
        var sections = new[] {
            SystemPromptSection.Cached("coding_philosophy", () => "cp"),
            SystemPromptSection.Dynamic("memory", () => "mem"),
            SystemPromptSection.Cached("intro", () => "intro"),
        };

        var result = PromptAssemblyPlanner.ApplyForPlan(sections, PromptAssemblyPlanner.DefaultPlanId);

        result.Select(s => s.Name).Should().Equal("coding_philosophy", "memory", "intro");
    }

    [Fact]
    public void AcceptanceFirstPlan_ReordersStaticPartsAndKeepsDynamicSuffixOrder() {
        var sections = new[] {
            SystemPromptSection.Cached("coding_philosophy", () => "cp"),
            SystemPromptSection.Dynamic("memory", () => "mem"),
            SystemPromptSection.Cached("verification", () => "v"),
            SystemPromptSection.Cached("intro", () => "intro"),
            SystemPromptSection.Dynamic("language", () => "lang"),
            SystemPromptSection.Cached("acceptance_first", () => "af"),
        };

        var result = PromptAssemblyPlanner.ApplyForPlan(sections, PromptAssemblyPlanner.AcceptanceFirstPlanId);

        result.Select(s => s.Name).Should().Equal(
            "intro", "acceptance_first", "verification", "coding_philosophy", "memory", "language");
        result.Take(4).Should().OnlyContain(s => !s.CacheBreak);
        result.Skip(4).Should().OnlyContain(s => s.CacheBreak);
    }

    [Fact]
    public void AcceptanceFirstPlan_OnRealAlwaysSections_KeepsAllPartsAndDynamicTail() {
        var original = PromptSectionRegistration.GetAlwaysSections().ToList();
        var originalDynamic = original.Where(s => s.CacheBreak).Select(s => s.Name).ToList();

        var result = PromptAssemblyPlanner.ApplyForPlan(original, PromptAssemblyPlanner.AcceptanceFirstPlanId);

        result.Select(s => s.Name).Should().OnlyHaveUniqueItems();
        result.Should().HaveCount(original.Count);
        var firstDynamic = result.ToList().FindIndex(s => s.CacheBreak);
        if (firstDynamic >= 0) {
            result.Skip(firstDynamic).Should().OnlyContain(s => s.CacheBreak);
            result.Skip(firstDynamic).Select(s => s.Name).Should().Equal(originalDynamic);
        }
        result.Take(6).Select(s => s.Name).Should().Equal(
            "intro", "cyber_risk", "system", "goal_driven", "system_reminders", "acceptance_first");
        result.Select(s => s.Name).ToList().IndexOf("verification")
            .Should().BeLessThan(result.Select(s => s.Name).ToList().IndexOf("coding_philosophy"));
    }

    [Fact]
    public void ApplyOrder_DynamicPartInPlan_ThrowsWithPartName() {
        var sections = new[] {
            SystemPromptSection.Cached("intro", () => "intro"),
            SystemPromptSection.Dynamic("memory", () => "mem"),
        };

        var act = () => PromptAssemblyPlanner.ApplyOrder(
            sections, PromptAssemblyPlanner.AcceptanceFirstPlanId, ["intro", "memory"]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*[PROMPT-PLAN]*memory*CacheBreak=true*");
    }

    [Fact]
    public async Task DefaultArm_NullAcceptanceFirstParagraph_DoesNotChangeBuiltPrefix() {
        await using var baseline = new SystemPromptBuilder();
        baseline.AddSection(SystemPromptSection.Cached("intro", () => "Intro"));
        baseline.AddSection(SystemPromptSection.Cached("verification", () => "Verify"));

        await using var withPlaceholder = new SystemPromptBuilder();
        withPlaceholder.AddSection(SystemPromptSection.Cached("intro", () => "Intro"));
        withPlaceholder.AddSection(SystemPromptSection.Cached("acceptance_first", (Func<string?>)(() => null)));
        withPlaceholder.AddSection(SystemPromptSection.Cached("verification", () => "Verify"));

        var expected = baseline.BuildPartitioned();
        var actual = withPlaceholder.BuildPartitioned();

        actual.StaticPrefix.Should().Be(expected.StaticPrefix);
        actual.DynamicSuffix.Should().Be(expected.DynamicSuffix);
    }

    [Fact]
    public void AcceptanceFirstPlan_ChangesOrderFingerprint_DefaultIsStable() {
        var original = PromptSectionRegistration.GetAlwaysSections().ToList();
        var reordered = PromptAssemblyPlanner.ApplyForPlan(original, PromptAssemblyPlanner.AcceptanceFirstPlanId);

        PromptAssemblyPlanner.ComputeOrderFingerprint(reordered)
            .Should().NotBe(PromptAssemblyPlanner.ComputeOrderFingerprint(original));
        PromptAssemblyPlanner.ComputeOrderFingerprint(original)
            .Should().Be(PromptAssemblyPlanner.ComputeOrderFingerprint(PromptSectionRegistration.GetAlwaysSections()));
    }
}