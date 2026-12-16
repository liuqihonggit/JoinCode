namespace McpToolRegistry.Tests;

/// <summary>
/// 时长防错中间件（ADR 0216）集成测试 — 只守关键点：
/// 宿主管线中 Bash.timeout 超阈值被拦截、确认码被消费不误传、阈值内放行。
/// <para>夹在 ArgumentRepair 与 SchemaValidation 之间，确认码必须先被摘掉。</para>
/// </summary>
[Collection(DurationConfirmMiddlewareTest.CollectionName)]
public sealed class DurationConfirmMiddlewareTest {
    public const string CollectionName = "DurationConfirmMiddleware.Serial";

    private const string SwitchEnv = "JCC_DURATION_CONFIRM";

    public DurationConfirmMiddlewareTest() {
        Environment.SetEnvironmentVariable(SwitchEnv, "1");
        Environment.SetEnvironmentVariable("JCC_PARAM_DURATION_CONFIRM_GUARD_CONFIRM_ABOVE_SECONDS", "120");
    }

    [Fact]
    public async Task TimeoutAboveThreshold_BlockedWithFactsAndHash() {
        await using var middleware = new DurationConfirmMiddleware(NullLogger<DurationConfirmMiddleware>.Instance);
        var context = CreateContext("Bash", ("timeout", JsonSerializer.SerializeToElement(300)));
        var called = false;

        await middleware.InvokeAsync(context, (_, _) => { called = true; return Task.CompletedTask; }, CancellationToken.None);

        called.Should().BeFalse("超阈值应短路，不调下一层");
        context.Result.Should().NotBeNull();
        context.Result!.IsError.Should().BeTrue();
        context.Result.ErrorCode.Should().Be(ToolErrorCode.DurationConfirmRequired.ToValue());
        context.Result.GetFirstText().Should().Contain("300 秒");
        context.Result.GetFirstText().Should().Contain("确认码");
    }

    [Fact]
    public async Task TimeoutWithMatchingHash_PassesAndHashConsumed() {
        var hash = DurationConfirmGuard.ComputeHash("Bash", "timeout", "300", DurationUnit.Seconds);
        await using var middleware = new DurationConfirmMiddleware(NullLogger<DurationConfirmMiddleware>.Instance);
        var context = CreateContext("Bash",
            ("timeout", JsonSerializer.SerializeToElement(300)),
            (DurationConfirmGuard.ConfirmHashParameter, JsonSerializer.SerializeToElement(hash)));
        var called = false;

        await middleware.InvokeAsync(context, (_, _) => { called = true; return Task.CompletedTask; }, CancellationToken.None);

        called.Should().BeTrue("确认码匹配应放行");
        context.Arguments.ContainsKey(DurationConfirmGuard.ConfirmHashParameter).Should().BeFalse("确认码须被消费，不进 schema/handler");
    }

    [Fact]
    public async Task TimeoutWithCancelHash_CancelsWithoutCallingNextLayer() {
        var cancelHash = DurationConfirmGuard.ComputeCancelHash("Bash", "timeout", "300", DurationUnit.Seconds);
        await using var middleware = new DurationConfirmMiddleware(NullLogger<DurationConfirmMiddleware>.Instance);
        var context = CreateContext("Bash",
            ("timeout", JsonSerializer.SerializeToElement(300)),
            (DurationConfirmGuard.ConfirmHashParameter, JsonSerializer.SerializeToElement(cancelHash)));
        var called = false;

        await middleware.InvokeAsync(context, (_, _) => { called = true; return Task.CompletedTask; }, CancellationToken.None);

        called.Should().BeFalse("取消码须短路，不执行工具");
        context.Result.Should().NotBeNull();
        context.Result!.ErrorCode.Should().Be(ToolErrorCode.DurationConfirmCancelled.ToValue());
        context.Result.GetFirstText().Should().Contain("未执行");
        context.Arguments.ContainsKey(DurationConfirmGuard.ConfirmHashParameter).Should().BeFalse("码须被消费");
    }

    [Fact]
    public async Task TimeoutWithinThreshold_Passes() {
        await using var middleware = new DurationConfirmMiddleware(NullLogger<DurationConfirmMiddleware>.Instance);
        var context = CreateContext("Bash", ("timeout", JsonSerializer.SerializeToElement(60)));
        var called = false;

        await middleware.InvokeAsync(context, (_, _) => { called = true; return Task.CompletedTask; }, CancellationToken.None);

        called.Should().BeTrue();
    }

    private static ToolExecutionContext CreateContext(string tool, params (string Key, JsonElement Value)[] args) {
        var dict = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in args) dict[key] = value;
        return new ToolExecutionContext {
            ToolName = tool,
            Arguments = dict,
        };
    }
}

[CollectionDefinition(DurationConfirmMiddlewareTest.CollectionName, DisableParallelization = true)]
public sealed class DurationConfirmMiddlewareCollection;
