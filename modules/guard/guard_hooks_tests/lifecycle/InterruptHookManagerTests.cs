namespace Core.Tests.Hooks.Lifecycle;

/// <summary>
/// Interrupt Hook 管理器测试 — 对齐 Claude Code 2.1.335：
/// 事件固定为 interrupt、不可阻断、无匹配器；载荷带 sessionId，子开关开时附 source/reason。
/// </summary>
public class InterruptHookManagerTests {
    private static Mock<IHookOrchestrator> SetupOrchestrator(out Func<Dictionary<string, JsonElement>?> captured) {
        Dictionary<string, JsonElement>? payload = null;
        var orchestrator = new Mock<IHookOrchestrator>();
        orchestrator.Setup(o => o.ExecuteHooksAsync(
                HookEvent.Interrupt,
                It.IsAny<Dictionary<string, JsonElement>>(),
                It.IsAny<string?>(),
                It.IsAny<SessionId?>(),
                It.IsAny<CancellationToken>()))
            .Returns((HookEvent _, Dictionary<string, JsonElement> body, string? _, SessionId? _, CancellationToken _) => {
                payload = body;
                return AsyncEnumerable.Empty<HookResult>();
            });
        captured = () => payload;
        return orchestrator;
    }

    [Fact]
    public async Task OnInterruptAsync_ReasonSwitchOn_PayloadHasSourceAndReason() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_INTERRUPT_HOOK");
        var prevReason = Environment.GetEnvironmentVariable("JCC_INTERRUPT_HOOK_REASON");
        try {
            Environment.SetEnvironmentVariable("JCC_INTERRUPT_HOOK", "1");
            Environment.SetEnvironmentVariable("JCC_INTERRUPT_HOOK_REASON", "1");
            var orchestrator = SetupOrchestrator(out var captured);
            await using var manager = new InterruptHookManager(orchestrator.Object);

            await manager.OnInterruptAsync(new InterruptHookContext { SessionId = SessionId.From("s-1"), Source = "user", Reason = "Esc" });

            captured().Should().NotBeNull();
            var payload = captured()!;
            payload["sessionId"].GetString().Should().Be("s-1");
            payload["source"].GetString().Should().Be("user");
            payload["reason"].GetString().Should().Be("Esc");
        } finally {
            Environment.SetEnvironmentVariable("JCC_INTERRUPT_HOOK", prevMaster);
            Environment.SetEnvironmentVariable("JCC_INTERRUPT_HOOK_REASON", prevReason);
        }
    }

    [Fact]
    public async Task OnInterruptAsync_ReasonSwitchOff_PayloadOnlySessionId() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_INTERRUPT_HOOK");
        var prevReason = Environment.GetEnvironmentVariable("JCC_INTERRUPT_HOOK_REASON");
        try {
            Environment.SetEnvironmentVariable("JCC_INTERRUPT_HOOK", "1");
            Environment.SetEnvironmentVariable("JCC_INTERRUPT_HOOK_REASON", "0");
            var orchestrator = SetupOrchestrator(out var captured);
            await using var manager = new InterruptHookManager(orchestrator.Object);

            await manager.OnInterruptAsync(new InterruptHookContext { SessionId = SessionId.From("s-2"), Source = "system" });

            captured().Should().NotBeNull();
            var payload = captured()!;
            payload.Should().ContainKey("sessionId");
            payload.Should().NotContainKey("source");
            payload.Should().NotContainKey("reason");
        } finally {
            Environment.SetEnvironmentVariable("JCC_INTERRUPT_HOOK", prevMaster);
            Environment.SetEnvironmentVariable("JCC_INTERRUPT_HOOK_REASON", prevReason);
        }
    }

    [Fact]
    public void InterruptEvent_IsNonBlockingWithoutMatcher() {
        HookEvent.Interrupt.ToValue().Should().Be("interrupt");
        HookEvent.Interrupt.RequiresMatcher().Should().BeFalse();
        HookEvent.Interrupt.SupportsBlocking().Should().BeFalse();
    }
}
