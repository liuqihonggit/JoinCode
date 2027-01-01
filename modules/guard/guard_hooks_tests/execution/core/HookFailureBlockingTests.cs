namespace Core.Tests.Hooks;

/// <summary>
/// 钩子失败升格测试 — onFailure: block（Codex 0.173 / Claude Code 2.1.317）：
/// 声明该选项的钩子失败（非零退出 / 异常 / 超时 → NonBlockingError）时升格为 Blocking，由上层拒绝本次工具执行。
/// </summary>
public class HookFailureBlockingTests {
    private static readonly BashCommandHook Armed = new() { Command = "exit 1", OnFailure = "block" };

    private static string?[] SetSwitches(string? master, string? detail) {
        var previous = new[] {
            Environment.GetEnvironmentVariable("JCC_HOOK_FAILURE_BLOCK"),
            Environment.GetEnvironmentVariable("JCC_HOOK_FAILURE_BLOCK_DETAIL")
        };
        Environment.SetEnvironmentVariable("JCC_HOOK_FAILURE_BLOCK", master);
        Environment.SetEnvironmentVariable("JCC_HOOK_FAILURE_BLOCK_DETAIL", detail);
        return previous;
    }

    private static void RestoreSwitches(string?[] previous) {
        Environment.SetEnvironmentVariable("JCC_HOOK_FAILURE_BLOCK", previous[0]);
        Environment.SetEnvironmentVariable("JCC_HOOK_FAILURE_BLOCK_DETAIL", previous[1]);
    }

    [Fact]
    public void Promote_FailedHookWithBlockOption_EscalatesToBlocking() {
        var previous = SetSwitches("1", "1");
        try {
            var result = HookFailureBlocking.Promote(Armed, HookResult.NonBlockingError("boom", "stderr text"));

            result.Outcome.Should().Be(HookOutcome.Blocking);
            result.PreventContinuation.Should().BeTrue("Blocking 工厂自带 PreventContinuation，上层循环据此提前 break");
            result.Message.Should().Contain("exit 1").And.Contain("stderr text");
            result.BlockingError.Should().NotBeNull();
            result.BlockingError!.Command.Should().Be("exit 1");
        } finally {
            RestoreSwitches(previous);
        }
    }

    [Fact]
    public void Promote_SuccessResult_IsUnchanged() {
        var previous = SetSwitches("1", "1");
        try {
            var input = HookResult.Success(message: "ok");

            HookFailureBlocking.Promote(Armed, input).Should().BeSameAs(input);
        } finally {
            RestoreSwitches(previous);
        }
    }

    [Fact]
    public void Promote_HookWithoutOption_KeepsNonBlockingError() {
        var previous = SetSwitches("1", "1");
        try {
            var input = HookResult.NonBlockingError("boom");
            var hook = new BashCommandHook { Command = "exit 1" };

            HookFailureBlocking.Promote(hook, input).Should().BeSameAs(input);
        } finally {
            RestoreSwitches(previous);
        }
    }

    [Fact]
    public void Promote_MasterOff_KeepsNonBlockingError() {
        var previous = SetSwitches("0", "1");
        try {
            var input = HookResult.NonBlockingError("boom");

            HookFailureBlocking.Promote(Armed, input).Should().BeSameAs(input);
        } finally {
            RestoreSwitches(previous);
        }
    }

    [Fact]
    public void Promote_DetailOff_UsesFixedShortMessage() {
        var previous = SetSwitches("1", "0");
        try {
            var result = HookFailureBlocking.Promote(Armed, HookResult.NonBlockingError("boom", "stderr secret detail"));

            result.Outcome.Should().Be(HookOutcome.Blocking);
            result.Message.Should().Contain("onFailure=block").And.NotContain("stderr secret detail");
        } finally {
            RestoreSwitches(previous);
        }
    }

    [Fact]
    public void Promote_CancelledResult_IsNotEscalated() {
        var previous = SetSwitches("1", "1");
        try {
            var cancelled = HookResult.Cancelled();

            HookFailureBlocking.Promote(Armed, cancelled).Should().BeSameAs(cancelled);
        } finally {
            RestoreSwitches(previous);
        }
    }

    [Fact]
    public void IsArmed_TrimsAndIgnoresCase() {
        var previous = SetSwitches("1", "1");
        try {
            var hook = new BashCommandHook { Command = "exit 1", OnFailure = " Block " };

            HookFailureBlocking.IsArmed(hook).Should().BeTrue();
            HookFailureBlocking.IsArmed(Armed).Should().BeTrue();
        } finally {
            RestoreSwitches(previous);
        }
    }

    [Fact]
    public void IsEqualTo_ComparesOnFailure() {
        var withOption = new BashCommandHook { Command = "exit 1", OnFailure = "block" };
        var withoutOption = new BashCommandHook { Command = "exit 1" };

        withOption.IsEqualTo(withoutOption).Should().BeFalse();
        withOption.IsEqualTo(withOption with { OnFailure = "block" }).Should().BeTrue();
    }

    [Fact]
    public async Task LoadHooksAsync_OnFailureBlock_ParsedAndPreservedOnWriteBack() {
        var fs = new InMemoryFileSystem();
        var filePath = "/test/settings.yml";
        await fs.WriteAllTextAsync(filePath, """
        hooks:
          preToolUse:
            - hooks:
                - type: command
                  command: exit 1
                  onFailure: block
        """);

        var provider = new JsonFileHookConfigurationProvider(filePath, HookSource.UserSettings, fs);
        var hooks = await provider.LoadHooksAsync();
        hooks.Should().ContainSingle();
        hooks[0].Command.OnFailure.Should().Be("block");

        await provider.AddHookAsync(HookEvent.Stop, null, new BashCommandHook { Command = "echo stop" });
        var text = await fs.ReadAllText(filePath);
        text.Should().Contain("onFailure: block");
        text.Should().NotContain("$hook_type");

        var reloaded = await provider.LoadHooksAsync();
        reloaded.Should().HaveCount(2);
        reloaded.Single(h => h.Event == HookEvent.PreToolUse).Command.OnFailure.Should().Be("block");
    }

    [Fact]
    public async Task ExecuteHooksAsync_FailedHookWithBlockOption_EscalatesToBlocking() {
        var previous = SetSwitches("1", "1");
        try {
            await using var orchestrator = CreateOrchestrator(new FunctionHook {
                Id = HookId.From("f-block"),
                OnFailure = "block",
                Callback = (_, _) => Task.FromResult(HookResult.NonBlockingError("boom", "callback failed"))
            });

            var results = await orchestrator.ExecuteHooksAsync(Input()).ToListAsync().ConfigureAwait(true);

            results.Should().ContainSingle().Which.Outcome.Should().Be(HookOutcome.Blocking);
        } finally {
            RestoreSwitches(previous);
        }
    }

    [Fact]
    public async Task ExecuteHooksAsync_FailedHookWithBlockOption_MasterOff_StaysNonBlockingError() {
        var previous = SetSwitches("0", "1");
        try {
            await using var orchestrator = CreateOrchestrator(new FunctionHook {
                Id = HookId.From("f-block"),
                OnFailure = "block",
                Callback = (_, _) => Task.FromResult(HookResult.NonBlockingError("boom"))
            });

            var results = await orchestrator.ExecuteHooksAsync(Input()).ToListAsync().ConfigureAwait(true);

            results.Should().ContainSingle().Which.Outcome.Should().Be(HookOutcome.NonBlockingError);
        } finally {
            RestoreSwitches(previous);
        }
    }

    [Fact]
    public async Task ExecuteHooksAsync_ExecutorException_EscalatesToBlocking() {
        var previous = SetSwitches("1", "1");
        try {
            // 工厂未注册 command 执行器 → GetExecutor 抛异常 → 编排器 catch 转 NonBlockingError → 按 onFailure: block 升格
            await using var orchestrator = CreateOrchestrator(Armed);

            var results = await orchestrator.ExecuteHooksAsync(Input()).ToListAsync().ConfigureAwait(true);

            var result = results.Should().ContainSingle().Subject;
            result.Outcome.Should().Be(HookOutcome.Blocking);
            result.Message.Should().Contain("No executor registered");
        } finally {
            RestoreSwitches(previous);
        }
    }

    private static HookInput Input() => new() {
        Event = HookEvent.PreToolUse,
        Payload = new Dictionary<string, JsonElement>()
    };

    private static HookOrchestrator CreateOrchestrator(params HookCommand[] hooks) {
        var configManager = new Mock<IHookConfigurationManager>();
        configManager
            .Setup(m => m.GetHooksForEventAsync(It.IsAny<HookEvent>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(hooks
                .Select(h => new SourcedHookConfig { Event = HookEvent.PreToolUse, Command = h, Source = HookSource.UserSettings })
                .ToList());

        var sessionManager = new Mock<ISessionHookManagerInternal>();
        sessionManager
            .Setup(m => m.GetSessionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SourcedHookConfig>());
        sessionManager
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook>());

        var factory = new HookExecutorFactory();
        factory.RegisterExecutor(new FunctionHookExecutor());

        var evaluator = new Mock<IHookConditionEvaluator>();
        evaluator
            .Setup(e => e.EvaluateAsync(It.IsAny<string?>(), It.IsAny<HookInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        return new HookOrchestrator(
            configManager.Object,
            factory,
            sessionManager.Object,
            new Mock<IHookEventBroadcaster>().Object,
            new Mock<IAsyncHookRegistry>().Object,
            evaluator.Object);
    }
}
