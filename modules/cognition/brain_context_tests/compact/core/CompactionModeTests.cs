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
    public async Task ChatContextManager_ClaudeCode_AppliesMicrocompactToRequestButMapReduceSeesOriginal() {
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

        var claudeCodeHistory = await sut.GetMessageListAsync().ConfigureAwait(true);
        var toolResults = claudeCodeHistory.Where(m => m.Role == MessageRole.Tool).ToList();
        toolResults.Should().HaveCount(6);
        toolResults[0].Content.Should().Be(ContentReplacementConstants.ToolResultClearedMessage,
            "默认 Claude Code 策略每轮请求只保留最近 5 个工具结果");
        toolResults.Skip(1).Should().OnlyContain(m => m.Content != ContentReplacementConstants.ToolResultClearedMessage);

        JoinCode.Abstractions.Configuration.FeatureFlags.JccCompactionRuntime.SetStrategy(
            JoinCode.Abstractions.Configuration.FeatureFlags.CompactionStrategy.MapReduce);
        var mapReduceHistory = await sut.GetMessageListAsync().ConfigureAwait(true);
        mapReduceHistory.Where(m => m.Role == MessageRole.Tool).Select(m => m.Content)
            .Should().Contain("result-0", "MapReduce 策略不叠加请求级微压缩");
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
