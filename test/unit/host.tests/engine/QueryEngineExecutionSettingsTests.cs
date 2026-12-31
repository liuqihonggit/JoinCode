namespace Host.Tests.Engine;

/// <summary>
/// TASK152 — 非交互路径的执行设置合并：`-p` / SDK 不经过 ChatOptionsFactory，
/// 快速模式与 effort 只能由 <see cref="IExecutionSettingsProvider"/> 直接供给查询引擎。
/// <para>锁两件事：开着的快速模式必须落到本轮执行设置（否则 `/fast on` 写了配置却不生效，
/// 这正是 TASK150 §6.2 的实测缺口）；显式指定的 effort 不能被提供者默认值顶掉。</para>
/// </summary>
public sealed class QueryEngineExecutionSettingsTests {
    [Fact]
    public void FastModeOn_Should_SetFastModeAndFastModel() {
        var merged = QueryEngine.MergeProviderExecutionSettings(
            new ChatOptions(),
            new FakeExecutionSettings { FastMode = true, FastModelId = "fast-model" });

        merged.FastMode.Should().BeTrue();
        merged.FastModelId.Should().Be("fast-model");
    }

    [Fact]
    public void FastModeOnWithoutFastModel_Should_LeaveSettingsUntouched() {
        var merged = QueryEngine.MergeProviderExecutionSettings(
            new ChatOptions(),
            new FakeExecutionSettings { FastMode = true, FastModelId = null });

        merged.FastMode.Should().BeFalse("只有开关没有模型时换不出来模型名，不能假装开了");
        merged.FastModelId.Should().BeNull();
    }

    [Fact]
    public void FastModeOff_Should_KeepPrimaryModel() {
        var merged = QueryEngine.MergeProviderExecutionSettings(
            new ChatOptions(),
            new FakeExecutionSettings { FastMode = false, FastModelId = "fast-model" });

        merged.FastMode.Should().BeFalse();
        merged.FastModelId.Should().BeNull();
    }

    [Fact]
    public void ExplicitEffort_Should_WinOverProviderDefault() {
        var merged = QueryEngine.MergeProviderExecutionSettings(
            new ChatOptions { EffortLevel = EffortLevel.High },
            new FakeExecutionSettings { EffortLevel = EffortLevel.Max });

        merged.EffortLevel.Should().Be(EffortLevel.High, "每轮请求显式指定的 effort 优先级更高");
    }

    [Fact]
    public void ProviderEffort_Should_FillWhenNothingSpecified() {
        var merged = QueryEngine.MergeProviderExecutionSettings(
            new ChatOptions(),
            new FakeExecutionSettings { EffortLevel = EffortLevel.Max });

        merged.EffortLevel.Should().Be(EffortLevel.Max);
    }

    [Fact]
    public void AutoEffort_Should_NotInjectAnyLevel() {
        var merged = QueryEngine.MergeProviderExecutionSettings(
            new ChatOptions(),
            new FakeExecutionSettings { EffortLevel = EffortLevel.Auto });

        merged.EffortLevel.Should().BeNull("Auto 表示「没指定」，写进请求会变成另一种语义");
    }

    [Fact]
    public void NoProvider_Should_ReturnInputAsIs() {
        var settings = new ChatOptions();

        var merged = QueryEngine.MergeProviderExecutionSettings(settings, provider: null);

        merged.Should().BeSameAs(settings);
    }

    /// <summary>执行设置提供者替身 — 只暴露本测试关心的四项。</summary>
    private sealed class FakeExecutionSettings : IExecutionSettingsProvider {
        public EffortLevel EffortLevel { get; set; } = EffortLevel.Auto;
        public bool ThinkingEnabled { get; set; }
        public bool FastMode { get; init; }
        public string? FastModelId { get; init; }
        public float? Temperature { get; set; }
        public int? MaxTokens { get; set; }
        public VerbosityLevel? Verbosity { get; set; }
        public ReasoningSummaryMode? ReasoningSummary { get; set; }
    }
}
