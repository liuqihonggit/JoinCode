
namespace Core.Tests.Query;

public class QueryEngineTests {
    [Fact]
    public void QueryEngineConfig_DefaultValues_ShouldBeCorrect() {
        var options = new QueryEngineConfig();

        options.Temperature.Should().Be(0.7f);
        options.MaxTokens.Should().Be(4000);
        options.TopP.Should().Be(0.95f);
        options.MaxToolCallIterations.Should().Be(128);
        options.EnableThinkingMode.Should().BeFalse();
    }

    [Fact]
    public void QueryStreamChunk_CreateContentChunk_ShouldHaveCorrectType() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.Content,
            Content = "Test content"
        };

        chunk.Type.Should().Be(AgentStreamChunkType.Content);
        chunk.Content.Should().Be("Test content");
    }

    [Fact]
    public void QueryStreamChunk_CreateToolCallChunk_ShouldHaveToolInfo() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.ToolCallStart,
            ToolName = "test_tool",
            ToolCallNumber = 1
        };

        chunk.Type.Should().Be(AgentStreamChunkType.ToolCallStart);
        chunk.ToolName.Should().Be("test_tool");
        chunk.ToolCallNumber.Should().Be(1);
    }

    [Fact]
    public void QueryStreamChunk_CreateCompleteChunk_ShouldHaveStats() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = "Final response",
            ExecutionTimeMs = 1500,
            TotalToolCalls = 3
        };

        chunk.Type.Should().Be(AgentStreamChunkType.Complete);
        chunk.ExecutionTimeMs.Should().Be(1500);
        chunk.TotalToolCalls.Should().Be(3);
    }

    [Theory]
    [InlineData(AgentStreamChunkType.Content)]
    [InlineData(AgentStreamChunkType.ThinkingStart)]
    [InlineData(AgentStreamChunkType.Thinking)]
    [InlineData(AgentStreamChunkType.ThinkingEnd)]
    [InlineData(AgentStreamChunkType.ToolCallStart)]
    [InlineData(AgentStreamChunkType.ToolCallEnd)]
    [InlineData(AgentStreamChunkType.ToolProgress)]
    [InlineData(AgentStreamChunkType.LoopDetected)]
    [InlineData(AgentStreamChunkType.TimingSummary)]
    [InlineData(AgentStreamChunkType.Complete)]
    [InlineData(AgentStreamChunkType.Error)]
    public void AgentStreamChunkType_AllTypes_ShouldBeDefined(AgentStreamChunkType type) {
        // 确保所有类型都能被正确解析
        Enum.IsDefined(typeof(AgentStreamChunkType), type).Should().BeTrue();
    }

    [Fact]
    public void QueryEngineConfig_RetrySettings_ShouldHaveDefaults() {
        var config = new QueryEngineConfig();

        config.Retry.Should().NotBeNull();
        config.Retry.MaxRetries.Should().Be(3);
        config.Retry.RetryDelayMs.Should().Be(1000);
        config.Retry.EnableExponentialBackoff.Should().BeTrue();
    }

    [Fact]
    public void QueryStreamChunk_CreateErrorChunk_ShouldHaveContent() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.Error,
            Content = "An error occurred"
        };

        chunk.Type.Should().Be(AgentStreamChunkType.Error);
        chunk.Content.Should().Be("An error occurred");
    }

    [Fact]
    public void QueryStreamChunk_CreateThinkingChunk_ShouldHaveCorrectType() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.Thinking,
            Content = "Thinking about the problem..."
        };

        chunk.Type.Should().Be(AgentStreamChunkType.Thinking);
    }

    [Fact]
    public void QueryStreamChunk_CreateToolCallEndChunk_ShouldHaveResult() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.ToolCallEnd,
            ToolName = FileToolName.FileRead.ToValue(),
            ToolCallNumber = 2,
            Content = "Tool execution completed"
        };

        chunk.Type.Should().Be(AgentStreamChunkType.ToolCallEnd);
        chunk.ToolName.Should().Be(FileToolName.FileRead.ToValue());
        chunk.ToolCallNumber.Should().Be(2);
    }

    [Fact]
    public void QueryStreamChunk_DefaultValues_ShouldBeZeroOrNull() {
        var chunk = new QueryStreamChunk();

        chunk.Type.Should().Be(default(AgentStreamChunkType));
        chunk.Content.Should().BeNull();
        chunk.ThinkingContent.Should().BeNull();
        chunk.ToolName.Should().BeNull();
        chunk.ToolCallId.Should().BeNull();
        chunk.ToolArguments.Should().BeNull();
        chunk.ToolCallNumber.Should().BeNull();
        chunk.ToolResult.Should().BeNull();
        chunk.ToolResultText.Should().BeNull();
        chunk.IsToolError.Should().BeFalse();
        chunk.StructuredPatch.Should().BeNull();
        chunk.ProgressMessage.Should().BeNull();
        chunk.ProgressType.Should().BeNull();
        chunk.LoopTriggerCount.Should().Be(0);
        chunk.LoopStartIndex.Should().Be(0);
        chunk.ExecutionTimeMs.Should().BeNull();
        chunk.Usage.Should().BeNull();
        chunk.ModelId.Should().BeNull();
        chunk.TotalToolCalls.Should().Be(0);
        chunk.CostUsd.Should().Be(0);
    }

    [Fact]
    public void QueryStreamChunk_NewFields_ShouldBeSettable() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.ToolProgress,
            ToolName = "WebSearch",
            ToolCallId = ToolCallId.From("call_123"),
            ProgressMessage = "Searching...",
            ProgressType = "query_update"
        };

        chunk.Type.Should().Be(AgentStreamChunkType.ToolProgress);
        chunk.ToolName.Should().Be("WebSearch");
        chunk.ToolCallId.Should().Be(ToolCallId.From("call_123"));
        chunk.ProgressMessage.Should().Be("Searching...");
        chunk.ProgressType.Should().Be("query_update");
    }

    [Fact]
    public void QueryStreamChunk_LoopDetectedFields_ShouldBeSettable() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.LoopDetected,
            LoopTriggerCount = 3,
            LoopStartIndex = 5,
            Content = "repeated pattern"
        };

        chunk.Type.Should().Be(AgentStreamChunkType.LoopDetected);
        chunk.LoopTriggerCount.Should().Be(3);
        chunk.LoopStartIndex.Should().Be(5);
        chunk.Content.Should().Be("repeated pattern");
    }

    [Theory]
    [InlineData(0.0f)]
    [InlineData(0.5f)]
    [InlineData(1.0f)]
    public void QueryEngineConfig_Temperature_ShouldAcceptValidValues(float temperature) {
        var config = new QueryEngineConfig { Temperature = temperature };
        config.Temperature.Should().Be(temperature);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(8000)]
    public void QueryEngineConfig_MaxTokens_ShouldAcceptValidValues(int maxTokens) {
        var config = new QueryEngineConfig { MaxTokens = maxTokens };
        config.MaxTokens.Should().Be(maxTokens);
    }

    [Fact]
    public void QueryEngineConfig_EnableThinkingMode_ShouldBeConfigurable() {
        var config = new QueryEngineConfig { EnableThinkingMode = true };
        config.EnableThinkingMode.Should().BeTrue();

        config = config with { EnableThinkingMode = false };
        config.EnableThinkingMode.Should().BeFalse();
    }

    [Fact]
    public void QueryStreamChunk_CostUsd_ShouldBeSettable() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.Complete,
            CostUsd = 0.05m
        };

        chunk.CostUsd.Should().Be(0.05m);
    }

    [Fact]
    public void QueryStreamChunk_ExecutionTimeMs_ShouldBeNullable() {
        var chunk = new QueryStreamChunk {
            Type = AgentStreamChunkType.Content,
            ExecutionTimeMs = null
        };

        chunk.ExecutionTimeMs.Should().BeNull();
    }

    [Fact]
    public void QueryEngineConfig_MaxToolCallIterations_ShouldHaveReasonableDefault() {
        var config = new QueryEngineConfig();

        // 默认128次应该足够大多数场景
        config.MaxToolCallIterations.Should().BeGreaterThan(10);
        config.MaxToolCallIterations.Should().BeLessThan(1000);
    }

    // ===== TASK031 阶段2.1 提取的 internal 子方法确定性测试 =====

    [Fact]
    public void BuildMaxIterationErrorChunk_ShouldReturnErrorChunkWithCorrectMessage() {
        var chunk = QueryChunkFactory.BuildMaxIterationErrorChunk(128);
        chunk.Type.Should().Be(AgentStreamChunkType.Error);
        chunk.Content.Should().Be("达到最大工具调用次数限制 (128)");
    }

    [Fact]
    public void BuildMaxIterationErrorChunk_DifferentValues_ShouldProduceDifferentMessages() {
        var chunk1 = QueryChunkFactory.BuildMaxIterationErrorChunk(50);
        var chunk2 = QueryChunkFactory.BuildMaxIterationErrorChunk(100);
        chunk1.Content.Should().NotBe(chunk2.Content);
    }

    [Fact]
    public void BuildRetryExhaustedErrorChunk_ShouldReturnErrorChunkWithCorrectMessage() {
        var chunk = QueryChunkFactory.BuildRetryExhaustedErrorChunk(3);
        chunk.Type.Should().Be(AgentStreamChunkType.Error);
        chunk.Content.Should().Be("执行失败，已达到最大重试次数 (3)");
    }

    [Fact]
    public void BuildCompletionChunk_ShouldSetAllFields() {
        var cacheParams = new JoinCode.Abstractions.LLM.Chat.CacheSafeParams();
        var chunk = QueryChunkFactory.BuildCompletionChunk("done", 1500L, 5, 1, 0.05m, cacheParams);
        chunk.Type.Should().Be(AgentStreamChunkType.Complete);
        chunk.Content.Should().Be("done");
        chunk.ExecutionTimeMs.Should().Be(1500L);
        chunk.TotalToolCalls.Should().Be(5);
        chunk.TotalTurns.Should().Be(1);
        chunk.CostUsd.Should().Be(0.05m);
        chunk.CacheSafeParams.Should().BeSameAs(cacheParams);
    }

    [Fact]
    public void BuildCompletionChunk_WithNullCacheSafeParams_ShouldAllowNull() {
        var chunk = QueryChunkFactory.BuildCompletionChunk("done", 100L, 0, 1, 0m, null);
        chunk.CacheSafeParams.Should().BeNull();
    }

    [Fact]
    public void BuildCompletionChunk_ShouldCarryUsage_ForSubagentTokenCorrection() {
        var usage = new JoinCode.Abstractions.LLM.Chat.TokenUsage(promptTokens: 300, completionTokens: 50);
        var chunk = QueryChunkFactory.BuildCompletionChunk("done", 100L, 0, 1, 0m, null, usage);
        chunk.Usage.Should().BeSameAs(usage);
        if (chunk.Usage is { } carried) {
            carried.TotalTokens.Should().Be(350);
        } else {
            throw new Xunit.Sdk.XunitException("Usage 应随 Complete chunk 携带（P7 权威校正数据源断裂）");
        }
    }

    [Fact]
    public void BuildCompletionChunk_WithoutUsage_ShouldKeepNull() {
        var chunk = QueryChunkFactory.BuildCompletionChunk("done", 100L, 0, 1, 0m, null);
        chunk.Usage.Should().BeNull();
    }

    // === TASK071 查询域 — StopReason 终态标记（对齐 TS result subtype）===

    [Fact]
    public void BuildCompletionChunk_CarriesEndTurnStopReason() {
        var chunk = QueryChunkFactory.BuildCompletionChunk("done", 100L, 0, 1, 0m, null);
        chunk.StopReason.Should().Be("end_turn");
    }

    [Fact]
    public void BuildMaxIterationErrorChunk_CarriesMaxTurnsStopReason() {
        QueryChunkFactory.BuildMaxIterationErrorChunk(128).StopReason.Should().Be("error_max_turns");
    }

    [Fact]
    public void BuildRetryExhaustedErrorChunk_CarriesMaxRetriesStopReason() {
        QueryChunkFactory.BuildRetryExhaustedErrorChunk(3).StopReason.Should().Be("error_max_retries");
    }

    [Fact]
    public void IsRetryable_HttpRequestExceptionWithoutStatusCode_ShouldReturnFalse() {
        IsRetryableWithEnvCleared(new HttpRequestException()).Should().BeFalse("连接级错误（无 StatusCode）不重试 — ResilientHttpExecutor 已重试");
    }

    [Fact]
    public void IsRetryable_HttpRequestExceptionWithStatusCode_ShouldReturnFalse() {
        // HttpRequestException 不重试 — ResilientHttpExecutor 已在其层重试，QueryEngine 再重试会三层叠加
        IsRetryableWithEnvCleared(new HttpRequestException("server error", null, HttpStatusCode.InternalServerError)).Should().BeFalse();
    }

    [Fact]
    public void IsRetryable_TimeoutException_ShouldReturnTrue() {
        IsRetryableWithEnvCleared(new TimeoutException()).Should().BeTrue();
    }

    [Fact]
    public void IsRetryable_TaskCanceledException_ShouldReturnFalse() {
        // Bug 29: 超时令牌触发的 TaskCanceledException 不应重试 —
        // 令牌已取消，重试会立即再次取消导致无限重试耗尽预算，最终返回空回复 rc=1 而非 rc=1240
        IsRetryableWithEnvCleared(new TaskCanceledException()).Should().BeFalse();
    }

    [Fact]
    public void IsRetryable_InvalidOperationException_ShouldReturnFalse() {
        IsRetryableWithEnvCleared(new InvalidOperationException()).Should().BeFalse();
    }

    [Fact]
    public void IsRetryable_WhenDisabledByEnv_ShouldReturnFalse() {
        var prev = Environment.GetEnvironmentVariable("JCC_DISABLE_RETRY");
        Environment.SetEnvironmentVariable("JCC_DISABLE_RETRY", "true");
        try {
            QueryEngine.IsRetryable(new HttpRequestException()).Should().BeFalse();
        } finally {
            Environment.SetEnvironmentVariable("JCC_DISABLE_RETRY", prev);
        }
    }

    [Fact]
    public async Task CalculateRetryDelay_NoBackoff_ShouldReturnConstantDelay() {
        var config = new QueryEngineConfig {
            Retry = new RetryConfig { RetryDelayMs = 500, EnableExponentialBackoff = false }
        };
        await using var engine = CreateQueryEngine(config);
        engine.CalculateRetryDelay(1).Should().Be(500);
        engine.CalculateRetryDelay(2).Should().Be(500);
        engine.CalculateRetryDelay(5).Should().Be(500);
    }

    [Fact]
    public async Task CalculateRetryDelay_ExponentialBackoff_Retry1_ShouldReturnBaseDelay() {
        var config = new QueryEngineConfig {
            Retry = new RetryConfig { RetryDelayMs = 1000, EnableExponentialBackoff = true }
        };
        await using var engine = CreateQueryEngine(config);
        engine.CalculateRetryDelay(1).Should().Be(1000);
    }

    [Fact]
    public async Task CalculateRetryDelay_ExponentialBackoff_Retry2_ShouldReturnDoubleDelay() {
        var config = new QueryEngineConfig {
            Retry = new RetryConfig { RetryDelayMs = 1000, EnableExponentialBackoff = true }
        };
        await using var engine = CreateQueryEngine(config);
        engine.CalculateRetryDelay(2).Should().Be(2000);
    }

    [Fact]
    public async Task CalculateRetryDelay_ExponentialBackoff_Retry3_ShouldReturnQuadrupleDelay() {
        var config = new QueryEngineConfig {
            Retry = new RetryConfig { RetryDelayMs = 1000, EnableExponentialBackoff = true }
        };
        await using var engine = CreateQueryEngine(config);
        engine.CalculateRetryDelay(3).Should().Be(4000);
    }

    [Fact]
    public async Task CalculateRetryDelay_ShouldClampToMaxDelay() {
        var config = new QueryEngineConfig {
            Retry = new RetryConfig { RetryDelayMs = 1000, EnableExponentialBackoff = true }
        };
        await using var engine = CreateQueryEngine(config);
        // retryCount=20: 1000 * 2^19 = 524288000 > MaxDelayMs(30000) → 钳制到 30000
        engine.CalculateRetryDelay(20).Should().Be(WorkflowConstants.Retry.MaxDelayMs);
    }

    private static bool IsRetryableWithEnvCleared(Exception ex) {
        var prev = Environment.GetEnvironmentVariable("JCC_DISABLE_RETRY");
        Environment.SetEnvironmentVariable("JCC_DISABLE_RETRY", null);
        try {
            return QueryEngine.IsRetryable(ex);
        } finally {
            Environment.SetEnvironmentVariable("JCC_DISABLE_RETRY", prev);
        }
    }

    // ─── TASK070 E2/DSG046 — 重试感知通知（NotifyRetry internal 测试面，CalculateRetryDelay 先例）───

    [Fact]
    public async Task NotifyRetry_OptionsCallback_InvokedWithNotification() {
        await using var engine = CreateQueryEngine();
        QueryRetryNotification? received = null;
        var context = CreateRetryContext(new QueryOptions { OnRetry = notification => received = notification });

        engine.NotifyRetry(context, "连接超时", attempt: 2, maxRetries: 3, delayMs: 2000);

        Assert.NotNull(received);
        received.Reason.Should().Be("连接超时");
        received.Attempt.Should().Be(2);
        received.MaxRetries.Should().Be(3);
        received.DelayMs.Should().Be(2000);
    }

    [Fact]
    public async Task NotifyRetry_CallbackThrows_SwallowedNotPropagated() {
        await using var engine = CreateQueryEngine();
        var context = CreateRetryContext(new QueryOptions { OnRetry = _ => throw new InvalidOperationException("回调异常") });

        var act = () => engine.NotifyRetry(context, "boom", 1, 3, 1000);

        act.Should().NotThrow("回调异常不应中断重试节奏");
    }

    [Fact]
    public async Task NotifyRetry_NoOptionsOrCallback_NoOp() {
        await using var engine = CreateQueryEngine();

        var act = () => engine.NotifyRetry(CreateRetryContext(options: null), "boom", 1, 3, 1000);

        act.Should().NotThrow("Options/OnRetry 缺省 = 静默重试旧行为");
    }

    private static QueryEngine CreateQueryEngine(QueryEngineConfig? config = null) {
        var mockKernel = new Mock<IChatClient>();
        var mockRegistry = new Mock<IToolRegistry>();
        var cfg = config ?? new QueryEngineConfig();
        return new QueryEngine(mockKernel.Object, mockRegistry.Object, Microsoft.Extensions.Options.Options.Create(cfg));
    }

    /// <summary>NotifyRetry 测试上下文 — QueryMiddlewareContext required 成员齐备（Kernel/Registry 为 mock 直传）。</summary>
    private static QueryMiddlewareContext CreateRetryContext(QueryOptions? options) {
        var mockKernel = new Mock<IChatClient>();
        var mockRegistry = new Mock<IToolRegistry>();
        return new QueryMiddlewareContext {
            UserInput = "test",
            ChatHistory = new MessageList(),
            Config = new QueryEngineConfig(),
            Kernel = mockKernel.Object,
            ToolRegistry = mockRegistry.Object,
            Options = options,
        };
    }
}