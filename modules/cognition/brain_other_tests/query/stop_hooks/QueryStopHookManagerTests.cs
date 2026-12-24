namespace Core.Tests.Query.StopHooks;

public class QueryStopHookManagerTests {
    private readonly QueryStopHookManager _manager = new(NullLogger<QueryStopHookManager>.Instance);

    [Fact]
    public async Task ExecuteStopHooksAsync_NoHooks_ShouldReturnStop() {
        var result = await _manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "timeout").ConfigureAwait(true);

        result.ShouldStop.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteStopHooksAsync_WithContinueHook_ShouldReturnStop() {
        var hook = CreateMockHook("hook-1", 10, StopHookResult.Continue());
        _manager.RegisterStopHook(hook.Object);

        var result = await _manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "timeout").ConfigureAwait(true);

        result.ShouldStop.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteStopHooksAsync_WithStopHook_ShouldShortCircuit() {
        var stopHook = CreateMockHook("stop-hook", 5, StopHookResult.Stop("budget exceeded"));
        var continueHook = CreateMockHook("continue-hook", 10, StopHookResult.Continue());

        _manager.RegisterStopHook(stopHook.Object);
        _manager.RegisterStopHook(continueHook.Object);

        var result = await _manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "timeout").ConfigureAwait(true);

        result.ShouldStop.Should().BeTrue();
        result.Message.Should().Be("budget exceeded");
        continueHook.Verify(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteStopHooksAsync_HookPriority_ShouldExecuteLowerPriorityFirst() {
        var executionOrder = new List<string>();
        var hook1 = CreateMockHook("hook-p1", 1, StopHookResult.Continue());
        var hook2 = CreateMockHook("hook-p5", 5, StopHookResult.Continue());
        var hook3 = CreateMockHook("hook-p10", 10, StopHookResult.Continue());

        hook1.Setup(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()))
            .Callback<StopHookContext, CancellationToken>((_, _) => executionOrder.Add("hook-p1"))
            .ReturnsAsync(StopHookResult.Continue());
        hook2.Setup(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()))
            .Callback<StopHookContext, CancellationToken>((_, _) => executionOrder.Add("hook-p5"))
            .ReturnsAsync(StopHookResult.Continue());
        hook3.Setup(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()))
            .Callback<StopHookContext, CancellationToken>((_, _) => executionOrder.Add("hook-p10"))
            .ReturnsAsync(StopHookResult.Continue());

        _manager.RegisterStopHook(hook3.Object);
        _manager.RegisterStopHook(hook1.Object);
        _manager.RegisterStopHook(hook2.Object);

        await _manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "timeout").ConfigureAwait(true);

        executionOrder.Should().Equal(["hook-p1", "hook-p5", "hook-p10"]);
    }

    [Fact]
    public void RegisterStopHook_NullHook_ShouldThrowArgumentNullException() {
        var act = () => _manager.RegisterStopHook(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void UnregisterStopHook_NullHookName_ShouldThrowArgumentNullException() {
        var act = () => _manager.UnregisterStopHook(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public async Task UnregisterStopHook_ExistingHook_ShouldRemoveHook() {
        var hook = CreateMockHook("removable-hook", 1, StopHookResult.Stop("stopped"));
        _manager.RegisterStopHook(hook.Object);

        _manager.UnregisterStopHook("removable-hook");

        var result = await _manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "timeout").ConfigureAwait(true);
        result.ShouldStop.Should().BeTrue();
        result.Message.Should().BeNull();
    }

    [Fact]
    public async Task ExecuteStopHooksAsync_EmptySessionId_ShouldThrowArgumentException() {
        var act = async () => await _manager.ExecuteStopHooksAsync(SessionId.Empty, "timeout").ConfigureAwait(true);

        await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(true);
    }

    [Fact]
    public async Task ExecuteStopHooksAsync_NullReason_ShouldThrowArgumentNullException() {
        var act = async () => await _manager.ExecuteStopHooksAsync(SessionId.From("session-1"), null!).ConfigureAwait(true);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(true);
    }

    [Fact]
    public async Task ExecuteStopHooksAsync_HookThrowsException_ShouldContinueToNextHook() {
        var failingHook = CreateMockHook("failing-hook", 1, StopHookResult.Continue());
        failingHook.Setup(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("hook failed"));

        var nextHook = CreateMockHook("next-hook", 5, StopHookResult.Stop("next stopped"));
        _manager.RegisterStopHook(failingHook.Object);
        _manager.RegisterStopHook(nextHook.Object);

        var result = await _manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "timeout").ConfigureAwait(true);

        result.ShouldStop.Should().BeTrue();
        result.Message.Should().Be("next stopped");
    }

    [Fact]
    public async Task ExecuteStopHooksAsync_Stopped_TraceRecordsContinuedThenBlockedWithReason() {
        var first = CreateMockHook("first", 1, StopHookResult.Continue("not yet"));
        var second = CreateMockHook("second", 5, StopHookResult.Block("need tidy-up"));
        var third = CreateMockHook("third", 10, StopHookResult.Continue());
        _manager.RegisterStopHook(first.Object);
        _manager.RegisterStopHook(second.Object);
        _manager.RegisterStopHook(third.Object);

        var result = await _manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "query-complete").ConfigureAwait(true);

        result.BlockingError.Should().Be("need tidy-up");
        result.Trace.Select(t => $"{t.Hook}:{t.Outcome}").Should().Equal("first:continued", "second:stopped");
        result.Trace[0].Reason.Should().Be("not yet");
        result.Trace[1].Reason.Should().Be("need tidy-up");
        third.Verify(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteStopHooksAsync_ErrorTrace_RecordsExceptionReasonAndContinues() {
        var failing = CreateMockHook("failing", 1, StopHookResult.Continue());
        failing.Setup(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));
        var next = CreateMockHook("next", 5, StopHookResult.Stop("done"));
        _manager.RegisterStopHook(failing.Object);
        _manager.RegisterStopHook(next.Object);

        var result = await _manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "timeout").ConfigureAwait(true);

        result.Trace.Select(t => $"{t.Hook}:{t.Outcome}").Should().Equal("failing:error", "next:stopped");
        result.Trace[0].Reason.Should().Contain("InvalidOperationException: boom");
    }

    [Fact]
    public async Task ExecuteStopHooksAsync_AllContinue_DefaultStopCarriesFullTrace() {
        var first = CreateMockHook("first", 1, StopHookResult.Continue("a"));
        var second = CreateMockHook("second", 2, StopHookResult.Continue());
        await using var manager = new QueryStopHookManager(hooks: [second.Object, first.Object]);

        var result = await manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "timeout").ConfigureAwait(true);

        result.ShouldStop.Should().BeTrue();
        result.Message.Should().BeNull();
        result.Trace.Select(t => $"{t.Hook}:{t.Priority}:{t.Outcome}").Should().Equal("first:1:continued", "second:2:continued");
    }

    [Fact]
    public void RegisterStopHook_DuplicateName_ShouldOverwrite() {
        var hook1 = CreateMockHook("same-name", 1, StopHookResult.Stop("first"));
        var hook2 = CreateMockHook("same-name", 5, StopHookResult.Continue("second"));

        _manager.RegisterStopHook(hook1.Object);
        _manager.RegisterStopHook(hook2.Object);

        hook2.Verify(h => h.Name, Times.AtLeastOnce());
    }

    /// <summary>
    /// TASK126（#40）— 容器里登记的 IQueryStopHook 必须在构造时被收进来。
    /// 这条用例盯的是「扩展点齐了但没人填」：过去 RegisterStopHook 只有测试在调，
    /// orders.yaml 的 query_stop_hooks 恒空，链跑得到、钩子永远是 0 个。
    /// </summary>
    [Fact]
    public async Task Constructor_CollectsInjectedHooks() {
        var hook = CreateMockHook("injected", 1, StopHookResult.Continue());
        await using var manager = new QueryStopHookManager(hooks: [hook.Object]);

        await manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "query-complete").ConfigureAwait(true);

        hook.Verify(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Constructor_InjectedHooksRespectPriority() {
        var order = new List<string>();
        var late = CreateMockHook("late", 9, StopHookResult.Continue());
        late.Setup(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("late"))
            .ReturnsAsync(StopHookResult.Continue());
        var early = CreateMockHook("early", 1, StopHookResult.Continue());
        early.Setup(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("early"))
            .ReturnsAsync(StopHookResult.Continue());
        await using var manager = new QueryStopHookManager(hooks: [late.Object, early.Object]);

        await manager.ExecuteStopHooksAsync(SessionId.From("session-1"), "query-complete").ConfigureAwait(true);

        order.Should().Equal(["early", "late"], "注入顺序无关，执行顺序由 Priority（orders.yaml 派生）决定");
    }

    private static Mock<IQueryStopHook> CreateMockHook(string name, int priority, StopHookResult result) {
        var mock = new Mock<IQueryStopHook>();
        mock.SetupGet(h => h.Name).Returns(name);
        mock.SetupGet(h => h.Priority).Returns(priority);
        mock.Setup(h => h.OnStopAsync(It.IsAny<StopHookContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);
        return mock;
    }
}