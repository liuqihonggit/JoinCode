namespace Brain.Tests.Context.Compact;

/// <summary>
/// 用户压缩策略运行期解析测试 — 默认 Claude Code、三策略切换、模型主动压缩正交开关与请求级微压缩。
/// </summary>
[Collection("EnvFlags")]
public sealed class CompactionModeTests : IDisposable {
    private readonly Mock<IStateService> _stateService = new();

    public CompactionModeTests() => ResetRuntime();

    public void Dispose() => ResetRuntime();

    private static void ResetRuntime() => JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.Reset();

    [Fact]
    public void Default_IsClaudeCode_WithModelProactiveDisabled() {
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.Strategy
            .Should().Be(JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.ClaudeCode);
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.StrategyValue.Should().Be("claude-code");
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.ModelProactive.Should().BeFalse();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionMode.IsClaudeCode.Should().BeTrue();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccAiContextMapMode.MapFoldEnabled.Should().BeFalse();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccContextHandoffMode.Enabled.Should().BeFalse();
    }

    [Fact]
    public void Runtime_MapReduce_EnablesMapFoldAndRetrievalWithoutShadow() {
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.SetStrategy(
            JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.MapReduce);

        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionMode.EffectiveStrategy
            .Should().Be(JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.MapReduce);
        JoinCode.Abstractions.Configuration.FeatureFlags.JccAiContextMapMode.MapFoldEnabled.Should().BeTrue();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccAiContextMapMode.Retrieval.Should().BeTrue();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccAiContextMapMode.MapFoldShadow.Should().BeFalse();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccAiContextMapMode.MapFoldMode
            .Should().Be(ContextMapFoldMode.MapFold);
        JoinCode.Abstractions.Configuration.FeatureFlags.JccContextHandoffMode.Mode
            .Should().Be(ContextHandoffMode.Legacy);
    }

    [Fact]
    public void Runtime_Handoff_EnablesFormalHandoffOnly() {
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.SetStrategy(
            JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.Handoff);

        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionMode.EffectiveStrategy
            .Should().Be(JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.Handoff);
        JoinCode.Abstractions.Configuration.FeatureFlags.JccContextHandoffMode.Mode
            .Should().Be(ContextHandoffMode.Handoff);
        JoinCode.Abstractions.Configuration.FeatureFlags.JccContextHandoffMode.Shadow.Should().BeFalse();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccAiContextMapMode.MapFoldEnabled.Should().BeFalse();
    }

    [Fact]
    public void Runtime_ModelProactive_EnablesAiSlashWithoutShadow() {
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.SetModelProactive(true);

        JoinCode.Abstractions.Configuration.FeatureFlags.JccAiContextMapMode.AiSlashEnabled.Should().BeTrue();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccAiContextMapMode.AiSlashCompactAllowed.Should().BeTrue();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccAiContextMapMode.AiSlashShadow.Should().BeFalse();
    }

    [Theory]
    [InlineData("claude-code", JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.ClaudeCode)]
    [InlineData("claude", JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.ClaudeCode)]
    [InlineData("map-reduce", JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.MapReduce)]
    [InlineData("mapreduce", JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.MapReduce)]
    [InlineData("handoff", JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.Handoff)]
    public void TryParseStrategy_AcceptsCanonicalAndAliases(string value, JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy expected) {
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.TryParseStrategy(value, out var parsed)
            .Should().BeTrue();
        parsed.Should().Be(expected);
    }

    [Fact]
    public void TryParseStrategy_RejectsUnknownValue() {
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.TryParseStrategy("bogus", out _)
            .Should().BeFalse();
        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.NormalizeStrategyValue("bogus")
            .Should().Be("claude-code");
    }

    [Fact]
    public async Task ChatContextManager_AllStrategies_StackRequestMicrocompactWhileCanonicalHistoryKeepsOriginal() {
        var microcompact = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        await using var sut = new ChatContextManager(
            _stateService.Object,
            NullLogger<ChatContextManager>.Instance,
            new ChatContextOptions { MicrocompactService = microcompact });

        for (var i = 0; i < 6; i++) {
            var id = ToolCallId.From($"call_{i}");
            await sut.AddAssistantToolCallMessageAsync(null, AssistantToolCallMetadata(id)).ConfigureAwait(true);
            await sut.AddToolResultMessageAsync($"result-{i}", ToolResultMetadata(id)).ConfigureAwait(true);
        }

        foreach (var strategy in new[] {
            JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.ClaudeCode,
            JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.MapReduce,
            JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.Handoff,
        }) {
            JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.SetStrategy(strategy);
            var requestHistory = await sut.GetMessageListAsync().ConfigureAwait(true);
            var requestToolResults = requestHistory.Where(m => m.Role == MessageRole.Tool).ToList();
            requestToolResults.Should().HaveCount(6);
            requestToolResults[0].Content.Should().Be(
                ContentReplacementConstants.ToolResultClearedMessage,
                $"{strategy} 策略的请求视图统一叠加微压缩（保留最近 5 个工具结果）");
            requestToolResults.Skip(1).Should().OnlyContain(m => m.Content != ContentReplacementConstants.ToolResultClearedMessage);

            var canonicalHistory = await sut.GetCanonicalMessageListAsync().ConfigureAwait(true);
            var canonicalToolResults = canonicalHistory.Where(m => m.Role == MessageRole.Tool).Select(m => m.Content).ToList();
            canonicalToolResults.Should().Equal(Enumerable.Range(0, 6).Select(i => $"result-{i}"),
                $"{strategy} 策略的规范历史必须保留原始工具结果，供持久化折叠读取");
        }
    }

    private static Dictionary<string, JsonElement> AssistantToolCallMetadata(ToolCallId id) {
        var toolCalls = new List<Dictionary<string, JsonElement>> {
            new() {
                ["Id"] = JsonSerializer.SerializeToElement(id),
                ["Name"] = JsonSerializer.SerializeToElement("bash"),
                ["Arguments"] = JsonSerializer.SerializeToElement("{}"),
            },
        };
        return new Dictionary<string, JsonElement> {
            ["ToolCalls"] = JsonSerializer.SerializeToElement(toolCalls, TestJsonContext.Default.ListDictionaryStringJsonElement),
        };
    }

    private static Dictionary<string, JsonElement> ToolResultMetadata(ToolCallId id) => new() {
        ["ToolCallId"] = JsonSerializer.SerializeToElement(id),
    };
}
