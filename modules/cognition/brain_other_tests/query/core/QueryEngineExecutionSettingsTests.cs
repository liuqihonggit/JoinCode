namespace Core.Tests.Query;

/// <summary>
/// QueryEngine 执行设置合并 — CLI 模型参数（verbosity / reasoning.summary）从
/// IExecutionSettingsProvider 补位到本轮 ChatOptions，显式覆盖优先。
/// </summary>
public sealed class QueryEngineExecutionSettingsTests {
    private static Mock<IExecutionSettingsProvider> CreateProvider(VerbosityLevel? verbosity, ReasoningSummaryMode? summary) {
        var provider = new Mock<IExecutionSettingsProvider>();
        provider.SetupGet(p => p.FastMode).Returns(false);
        provider.SetupGet(p => p.FastModelId).Returns((string?)null);
        provider.SetupGet(p => p.EffortLevel).Returns(EffortLevel.Auto);
        provider.SetupGet(p => p.Verbosity).Returns(verbosity);
        provider.SetupGet(p => p.ReasoningSummary).Returns(summary);
        return provider;
    }

    [Fact]
    public void MergeProvider_FillsVerbosityAndSummary_WhenSettingsLackThem() {
        var provider = CreateProvider(VerbosityLevel.Low, ReasoningSummaryMode.Concise).Object;

        var merged = QueryEngine.MergeProviderExecutionSettings(new ChatOptions(), provider);

        merged.Verbosity.Should().Be(VerbosityLevel.Low);
        merged.ReasoningSummary.Should().Be(ReasoningSummaryMode.Concise);
    }

    [Fact]
    public void MergeProvider_KeepsExplicitOverrides() {
        var settings = new ChatOptions {
            Verbosity = VerbosityLevel.High,
            ReasoningSummary = ReasoningSummaryMode.None,
        };
        var provider = CreateProvider(VerbosityLevel.Low, ReasoningSummaryMode.Auto).Object;

        var merged = QueryEngine.MergeProviderExecutionSettings(settings, provider);

        merged.Verbosity.Should().Be(VerbosityLevel.High);
        merged.ReasoningSummary.Should().Be(ReasoningSummaryMode.None);
    }
}
