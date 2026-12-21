namespace Abs.Tests.FeatureFlags;

/// <summary>
/// 参数目录（ADR 0213 扩展）— parameters 段加载、double/float 解析、两段查找、fail-closed。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class FeatureFlagCatalogParametersTests {
    [Fact]
    public void Default_Parameters_NotEmpty() {
        FeatureFlagCatalog.Default.Parameters.Should().NotBeEmpty("feature_flags.yaml 应含 parameters 段");
    }

    [Fact]
    public void Default_AllSections_LoadWithoutThrow() {
        var data = FeatureFlagCatalog.Default;
        data.Flags.Should().HaveCount(27);
        data.Thresholds.Should().HaveCount(6);
        data.Parameters.Count.Should().BeGreaterThan(200);
    }

    [Fact]
    public void GetDouble_PreRequestBudget_ReadsYamlDefault() {
        // EmergencyThreshold 在 PreRequestBudgetGuardMiddleware，默认 1.0
        var value = FeatureFlagCatalog.GetDouble("PreRequestBudgetGuardMiddleware.EmergencyThreshold");
        value.Should().BeApproximately(1.0, 1e-9);
    }

    [Fact]
    public void GetInt_FromParameters_ReadsYamlDefault() {
        // MinVerifierLength 在 PkceGenerator，默认 43
        var value = FeatureFlagCatalog.GetInt("PkceGenerator.MinVerifierLength");
        value.Should().Be(43);
    }

    [Fact]
    public void GetDecimal_BudgetAndPricingDefault_ReadsYamlDefault() {
        // decimal 类型参数（阶段三补齐）：会议预算默认值 / 兜底计费单价
        FeatureFlagCatalog.GetDecimal("MeetingConfigValidator.DefaultBudgetUsd").Should().Be(200m);
        FeatureFlagCatalog.GetDecimal("ModelPricingTable.DefaultCompletionCostPer1K").Should().Be(0.03m);
    }

    [Fact]
    public void GetTimeSpan_FromParameters_ReadsYamlDefault() {
        // 时长参数（long 毫秒，key 以 Ms 结尾）经 GetTimeSpan 转为 TimeSpan
        FeatureFlagCatalog.GetTimeSpan("GitHubApiClient.PortCheckTimeoutMs").Should().Be(TimeSpan.FromSeconds(2));
        FeatureFlagCatalog.GetTimeSpan("AttentionFatigueDetector.CumulativeWindowMs").Should().Be(TimeSpan.FromDays(3650));
    }

    [Fact]
    public void GetTimeSpan_UnknownKey_Throws() {
        var act = () => FeatureFlagCatalog.GetTimeSpan("NoSuchParam.__missing_ms__");
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GetInt_UnknownKey_Throws() {
        var act = () => FeatureFlagCatalog.GetInt("NoSuchParam.__missing__");
        act.Should().Throw<InvalidOperationException>();
    }
}
