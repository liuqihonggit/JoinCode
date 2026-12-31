namespace Brain.Tests.Context;

/// <summary>
/// ChatOptionsFactory 执行设置测试 — 验证 Temperature/MaxTokens 从
/// IExecutionSettingsProvider 覆盖默认 LlmParameters.Chat（GUI 滑块接入引擎的契约）。
/// </summary>
public sealed class ChatOptionsFactoryTests {
    private static ChatOptionsFactory CreateFactory(IExecutionSettingsProvider? provider = null) {
        var contextManager = new Mock<IChatContextManager>();
        return new ChatOptionsFactory(contextManager.Object, provider);
    }

    [Fact]
    public void Create_WithProviderTemperatureAndMaxTokens_OverridesLlmParameters() {
        var provider = new Mock<IExecutionSettingsProvider>();
        provider.Setup(p => p.Temperature).Returns(1.2f);
        provider.Setup(p => p.MaxTokens).Returns(5000);

        var options = CreateFactory(provider.Object).Create();

        options.Temperature.Should().Be(1.2f);
        options.MaxTokens.Should().Be(5000);
    }

    [Fact]
    public void Create_WithoutProviderTemperatureAndMaxTokens_FallsBackToLlmParameters() {
        var provider = new Mock<IExecutionSettingsProvider>();
        provider.Setup(p => p.Temperature).Returns((float?)null);
        provider.Setup(p => p.MaxTokens).Returns((int?)null);

        var options = CreateFactory(provider.Object).Create();

        options.Temperature.Should().Be(LlmParameters.Chat.Temperature);
        options.MaxTokens.Should().Be(LlmParameters.Chat.MaxTokens);
    }

    [Fact]
    public void Create_WithoutProvider_FallsBackToLlmParameters() {
        var options = CreateFactory().Create();

        options.Temperature.Should().Be(LlmParameters.Chat.Temperature);
        options.MaxTokens.Should().Be(LlmParameters.Chat.MaxTokens);
    }

    [Fact]
    public void Create_WithProviderThinkingEnabled_SetsThinkingEnabled() {
        var provider = new Mock<IExecutionSettingsProvider>();
        provider.Setup(p => p.ThinkingEnabled).Returns(true);

        var options = CreateFactory(provider.Object).Create();

        options.ThinkingEnabled.Should().BeTrue(
            "provider.ThinkingEnabled=true 时映射到 ChatOptions.ThinkingEnabled,DeepSeek V4 据此发 thinking 字段");
    }

    [Fact]
    public void Create_WithoutProviderThinkingEnabled_DefaultsFalse() {
        var provider = new Mock<IExecutionSettingsProvider>();
        provider.Setup(p => p.ThinkingEnabled).Returns(false);

        var options = CreateFactory(provider.Object).Create();

        options.ThinkingEnabled.Should().BeFalse();
    }

    [Fact]
    public void Create_WithProviderVerbosityAndReasoningSummary_MapsToChatOptions() {
        var provider = new Mock<IExecutionSettingsProvider>();
        provider.Setup(p => p.Verbosity).Returns(VerbosityLevel.Low);
        provider.Setup(p => p.ReasoningSummary).Returns(ReasoningSummaryMode.Concise);

        var options = CreateFactory(provider.Object).Create();

        options.Verbosity.Should().Be(VerbosityLevel.Low);
        options.ReasoningSummary.Should().Be(ReasoningSummaryMode.Concise);
    }
}