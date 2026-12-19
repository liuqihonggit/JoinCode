namespace Brain.Tests.Context.Compact.Guard;

/// <summary>DSG062 P2-4 / TASK317：压缩守卫 YAML 严格加载、关键词单一数据源与规则轨迹测试。</summary>
public class CompactGuardConfigTests {
    private static string LoadDefaultYaml() {
        using var stream = typeof(CompactGuardConfig).Assembly.GetManifestResourceStream(CompactGuardConfig.ResourceName)
            ?? throw new InvalidOperationException("缺少内嵌资源 " + CompactGuardConfig.ResourceName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void DefaultConfig_HasRulesAndKeywords() {
        var config = CompactGuardConfig.Parse(LoadDefaultYaml(), "test");
        Assert.Equal(["non-empty", "gibberish", "collapse", "repetition", "intervention-keyword", "format", "default-valid"], config.Rules);
        Assert.Contains("请总结", config.InterventionKeywords);
        Assert.Contains("I'll continue", config.SelfReferenceKeywords);
        Assert.Contains("[truncated]", config.TruncationMarkers);
    }

    [Fact]
    public void MissingKeywordKey_Throws() {
        var yaml = LoadDefaultYaml().Replace("self_reference_keywords:", "renamed_keywords:");
        Assert.Throws<InvalidOperationException>(() => CompactGuardConfig.Parse(yaml, "test"));
    }

    [Fact]
    public void UnknownRule_OrAllDisabled_Throws() {
        var unknown = LoadDefaultYaml().Replace("id: format", "id: bogus");
        Assert.Throws<InvalidOperationException>(() => CompactGuardConfig.Parse(unknown, "test"));
        var disabled = LoadDefaultYaml().Replace("enabled: true", "enabled: false");
        Assert.Throws<InvalidOperationException>(() => CompactGuardConfig.Parse(disabled, "test"));
    }

    [Fact]
    public async Task Guard_ExposesRuleTrace_AndUsesYamlKeywords() {
        await using var guard = new CompactOutputGuard();
        var ok = guard.Validate("The user asked about implementing a new feature.\nThe assistant provided a detailed response with code examples.\nThey discussed multiple approaches and chose the simplest one.", 5000);
        ok.IsValid.Should().BeTrue();
        ok.FailedRuleId.Should().Be("default-valid");
        ok.RuleTrace.Should().ContainInOrder("non-empty", "gibberish", "collapse", "repetition", "intervention-keyword", "format", "default-valid");

        var contaminated = guard.Validate("The user asked about implementing a new feature.\n请总结 the assistant response with code examples.\nThey discussed multiple approaches and chose the simplest one.", 5000);
        contaminated.IsValid.Should().BeFalse();
        contaminated.FailedRuleId.Should().Be("intervention-keyword");
        contaminated.SanitizedSummary.Should().NotContain("请总结");
    }
}