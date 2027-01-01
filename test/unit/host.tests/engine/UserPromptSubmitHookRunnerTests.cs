namespace Host.Tests.Engine;

/// <summary>
/// UserPromptSubmit hook 执行器测试（TASK130-A5）— 该执行器是回落管道（ChatTelemetryPreHook）与
/// 主代理路径（SessionController）共用的唯一实现，所以要在这里锁定三件事：
/// 阻断会中止回合、<c>additionalContext</c> 与 <c>systemMessage</c> 走不同出口、无编排器时 fail-soft。
/// </summary>
public sealed class UserPromptSubmitHookRunnerTests
{
    [Fact]
    public async Task RunAsync_NullOrchestrator_ReturnsEmptyOutcome()
    {
        var outcome = await UserPromptSubmitHookRunner.RunAsync(null, "hi", SessionId.From("s1"), CancellationToken.None);

        Assert.False(outcome.Blocked);
        Assert.Null(outcome.AdditionalContext);
        Assert.Empty(outcome.SystemNotices);
    }

    /// <summary>additionalContext 进注入、systemMessage 进旁白 —— 两者不得混用出口。</summary>
    [Fact]
    public async Task RunAsync_SeparatesAdditionalContextFromSystemMessage()
    {
        var orchestrator = new FakeHookOrchestrator(
            new HookResult { Outcome = HookOutcome.Success, AdditionalContext = "上下文注入" },
            new HookResult { Outcome = HookOutcome.Success, SystemMessage = "旁白一" },
            new HookResult { Outcome = HookOutcome.Success, SystemMessage = "旁白二" });

        var outcome = await UserPromptSubmitHookRunner.RunAsync(orchestrator, "hi", SessionId.From("s1"), CancellationToken.None);

        Assert.False(outcome.Blocked);
        Assert.Equal("上下文注入", outcome.AdditionalContext);
        Assert.Equal(["旁白一", "旁白二"], outcome.SystemNotices);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task RunAsync_BlockingOrPreventContinuation_SetsBlocked(bool blocking, bool preventContinuation)
    {
        var orchestrator = new FakeHookOrchestrator(new HookResult {
            Outcome = blocking ? HookOutcome.Blocking : HookOutcome.Success,
            PreventContinuation = preventContinuation,
            SystemMessage = "不应被采纳的旁白",
        });

        var outcome = await UserPromptSubmitHookRunner.RunAsync(orchestrator, "hi", SessionId.From("s1"), CancellationToken.None);

        Assert.True(outcome.Blocked);
        Assert.Empty(outcome.SystemNotices);
    }

    /// <summary>空/缺省字段不产生噪音出口。</summary>
    [Fact]
    public async Task RunAsync_EmptyFields_ProduceNoOutput()
    {
        var orchestrator = new FakeHookOrchestrator(
            new HookResult { Outcome = HookOutcome.Success, AdditionalContext = string.Empty, SystemMessage = string.Empty });

        var outcome = await UserPromptSubmitHookRunner.RunAsync(orchestrator, "hi", SessionId.From("s1"), CancellationToken.None);

        Assert.False(outcome.Blocked);
        Assert.Null(outcome.AdditionalContext);
        Assert.Empty(outcome.SystemNotices);
    }

    /// <summary>三级开关全开时，attachments / model / context_window 按取值进入载荷且值正确。</summary>
    [Fact]
    public async Task RunAsync_WithAttachmentsAndRuntimeContext_PopulatesPayload()
    {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT");
        var prevAttach = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS");
        var prevRuntime = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME");
        try {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", "1");
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS", "1");
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", "1");

            var orchestrator = new FakeHookOrchestrator(new HookResult { Outcome = HookOutcome.Success });
            var attachments = new[] { new HookPromptAttachment("shot.png", "image", "/tmp/shot.png") };

            await UserPromptSubmitHookRunner.RunAsync(
                orchestrator, "hi", SessionId.From("s1"), CancellationToken.None,
                attachments, "claude-sonnet-5", 200_000);

            Assert.NotNull(orchestrator.Payload);
            Assert.Equal("claude-sonnet-5", orchestrator.Payload["model"].GetString());
            Assert.Equal(200_000, orchestrator.Payload["context_window"].GetProperty("context_window_size").GetInt32());
            Assert.Equal(1, orchestrator.Payload["attachments"].GetArrayLength());
            Assert.Equal("shot.png", orchestrator.Payload["attachments"][0].GetProperty("name").GetString());
            Assert.Equal("image", orchestrator.Payload["attachments"][0].GetProperty("media").GetString());
            Assert.Equal("/tmp/shot.png", orchestrator.Payload["attachments"][0].GetProperty("fileReference").GetString());
        } finally {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", prevMaster);
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS", prevAttach);
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", prevRuntime);
        }
    }

    /// <summary>运行上下文 / 附件为 null 时，对应键不进入载荷（开关全开也不补空值）。</summary>
    [Fact]
    public async Task RunAsync_NullAttachmentsAndRuntimeContext_OmitsOptionalKeys()
    {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT");
        var prevAttach = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS");
        var prevRuntime = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME");
        try {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", "1");
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS", "1");
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", "1");

            var orchestrator = new FakeHookOrchestrator(new HookResult { Outcome = HookOutcome.Success });

            await UserPromptSubmitHookRunner.RunAsync(orchestrator, "hi", SessionId.From("s1"), CancellationToken.None)
                ;

            Assert.NotNull(orchestrator.Payload);
            Assert.DoesNotContain("attachments", orchestrator.Payload.Keys);
            Assert.DoesNotContain("model", orchestrator.Payload.Keys);
            Assert.DoesNotContain("context_window", orchestrator.Payload.Keys);
        } finally {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", prevMaster);
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_ATTACHMENTS", prevAttach);
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", prevRuntime);
        }
    }

    /// <summary>总开关关闭时，即使传入取值，载荷也只保留 prompt / session_id。</summary>
    [Fact]
    public async Task RunAsync_MasterOff_LeavesPayloadUntouched()
    {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT");
        try {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", "0");

            var orchestrator = new FakeHookOrchestrator(new HookResult { Outcome = HookOutcome.Success });
            var attachments = new[] { new HookPromptAttachment("a.png", "image", null) };

            await UserPromptSubmitHookRunner.RunAsync(
                orchestrator, "hi", SessionId.From("s1"), CancellationToken.None,
                attachments, "claude-sonnet-5", 200_000);

            Assert.NotNull(orchestrator.Payload);
            Assert.Equal(["prompt", "session_id"], orchestrator.Payload.Keys);
        } finally {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", prevMaster);
        }
    }

    /// <summary>运行上下文子开关关闭时，model / context_window 不进入载荷（附件子开关不受影响）。</summary>
    [Fact]
    public async Task RunAsync_RuntimeSubOff_OmitsModelAndContextWindow()
    {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT");
        var prevRuntime = Environment.GetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME");
        try {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", "1");
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", "0");

            var orchestrator = new FakeHookOrchestrator(new HookResult { Outcome = HookOutcome.Success });

            await UserPromptSubmitHookRunner.RunAsync(
                orchestrator, "hi", SessionId.From("s1"), CancellationToken.None,
                attachments: null, "claude-sonnet-5", 200_000);

            Assert.NotNull(orchestrator.Payload);
            Assert.DoesNotContain("model", orchestrator.Payload.Keys);
            Assert.DoesNotContain("context_window", orchestrator.Payload.Keys);
        } finally {
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_CONTEXT", prevMaster);
            Environment.SetEnvironmentVariable("JCC_USER_PROMPT_SUBMIT_RUNTIME", prevRuntime);
        }
    }

    /// <summary>解析器：快速模式激活时取快速模型名，窗口取解析器返回值。</summary>
    [Fact]
    public void ResolveRuntimeContext_FastActive_UsesFastModelAndWindow()
    {
        var fastMode = new Mock<IFastModeService>();
        fastMode.Setup(f => f.IsFastModeActive).Returns(true);
        fastMode.Setup(f => f.PrimaryModelId).Returns("claude-sonnet-5");
        fastMode.Setup(f => f.FastModelId).Returns("gpt-fast-4");
        var resolver = new Mock<IContextWindowResolver>();
        resolver.Setup(r => r.ResolveCurrentContextWindow()).Returns(128_000);
        var services = new ServiceCollection()
            .AddSingleton(fastMode.Object)
            .AddSingleton(resolver.Object)
            .BuildServiceProvider();

        var runtime = UserPromptSubmitHookRunner.ResolveRuntimeContext(services);

        Assert.Equal("gpt-fast-4", runtime.EngineName);
        Assert.Equal(128_000, runtime.WindowSpan);
    }

    /// <summary>解析器：非快速模式取主模型名；解析器缺失时窗口为 null。</summary>
    [Fact]
    public void ResolveRuntimeContext_NotFast_UsesPrimaryModel()
    {
        var fastMode = new Mock<IFastModeService>();
        fastMode.Setup(f => f.IsFastModeActive).Returns(false);
        fastMode.Setup(f => f.PrimaryModelId).Returns("claude-sonnet-5");
        fastMode.Setup(f => f.FastModelId).Returns("gpt-fast-4");
        var services = new ServiceCollection().AddSingleton(fastMode.Object).BuildServiceProvider();

        var runtime = UserPromptSubmitHookRunner.ResolveRuntimeContext(services);

        Assert.Equal("claude-sonnet-5", runtime.EngineName);
        Assert.Null(runtime.WindowSpan);
    }

    /// <summary>解析器：容器为 null 或服务缺失时两项均为 null，fail-soft 不抛异常。</summary>
    [Fact]
    public void ResolveRuntimeContext_MissingOrNullServices_ReturnsNulls()
    {
        var emptyServices = new ServiceCollection().BuildServiceProvider();

        var fromEmpty = UserPromptSubmitHookRunner.ResolveRuntimeContext(emptyServices);
        Assert.Null(fromEmpty.EngineName);
        Assert.Null(fromEmpty.WindowSpan);

        var fromNull = UserPromptSubmitHookRunner.ResolveRuntimeContext(null);
        Assert.Null(fromNull.EngineName);
        Assert.Null(fromNull.WindowSpan);
    }

    /// <summary>测试替身 — 按给定结果序列返回，记录收到的 hook 事件与载荷供断言。</summary>
    private sealed class FakeHookOrchestrator(params HookResult[] results) : IHookOrchestrator
    {
        public HookEvent? LastEvent { get; private set; }

        public string? LastPrompt { get; private set; }

        public Dictionary<string, JsonElement> Payload { get; private set; } = [];

        public IAsyncEnumerable<HookResult> ExecuteHooksAsync(
            HookInput input, CancellationToken cancellationToken = default) =>
            ExecuteHooksAsync(input.Event, input.Payload, input.Matcher, input.SessionId, cancellationToken);

        public async IAsyncEnumerable<HookResult> ExecuteHooksAsync(
            HookEvent hookEvent,
            Dictionary<string, JsonElement> payload,
            string? matcher = null,
            SessionId? sessionId = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) {
            LastEvent = hookEvent;
            LastPrompt = payload.TryGetValue("prompt", out var prompt) ? prompt.GetString() : null;
            Payload = new Dictionary<string, JsonElement>(payload);
            foreach (var result in results) {
                cancellationToken.ThrowIfCancellationRequested();
                yield return result;
                await Task.Yield();
            }
        }

        public void RegisterHookEventHandler(Action<HookExecutionEvent> handler) { }

        public void UnregisterHookEventHandler(Action<HookExecutionEvent> handler) { }
    }
}
