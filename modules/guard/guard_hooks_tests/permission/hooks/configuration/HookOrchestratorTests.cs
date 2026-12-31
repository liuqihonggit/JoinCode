
namespace Core.Tests.Hooks;

/// <summary>
/// HookOrchestrator 集成测试
/// </summary>
public class HookOrchestratorTests {
    private readonly HookOrchestrator _orchestrator;
    private readonly Mock<IHookConfigurationManager> _configManagerMock;
    private readonly Mock<ISessionHookManagerInternal> _sessionManagerMock;
    private readonly Mock<IHookEventBroadcaster> _broadcasterMock;
    private readonly Mock<IAsyncHookRegistry> _asyncRegistryMock;
    private readonly Mock<IHookConditionEvaluator> _conditionEvaluatorMock;

    public HookOrchestratorTests() {
        _configManagerMock = new Mock<IHookConfigurationManager>();
        _sessionManagerMock = new Mock<ISessionHookManagerInternal>();
        _broadcasterMock = new Mock<IHookEventBroadcaster>();
        _asyncRegistryMock = new Mock<IAsyncHookRegistry>();
        _conditionEvaluatorMock = new Mock<IHookConditionEvaluator>();

        var executorFactory = new HookExecutorFactory();
        executorFactory.RegisterExecutor(new FunctionHookExecutor());

        _conditionEvaluatorMock
            .Setup(e => e.EvaluateAsync(It.IsAny<string?>(), It.IsAny<HookInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _configManagerMock
            .Setup(m => m.GetHooksForEventAsync(It.IsAny<HookEvent>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SourcedHookConfig>());

        _sessionManagerMock
            .Setup(m => m.GetSessionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SourcedHookConfig>());

        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook>());

        _orchestrator = new HookOrchestrator(
            _configManagerMock.Object,
            executorFactory,
            _sessionManagerMock.Object,
            _broadcasterMock.Object,
            _asyncRegistryMock.Object,
            _conditionEvaluatorMock.Object);
    }

    [Fact]
    public async Task ExecuteHooksAsync_NoHooks_ShouldReturnEmpty() {
        _configManagerMock
            .Setup(m => m.GetHooksForEventAsync(It.IsAny<HookEvent>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SourcedHookConfig>());

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            Payload = new Dictionary<string, JsonElement>()
        };

        var results = await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        results.Should().BeEmpty();
    }

    [Fact]
    public async Task ExecuteHooksAsync_WithFunctionHook_ShouldExecuteAndReturnResult() {
        var hookExecuted = false;
        var functionHook = new FunctionHook {
            Id = HookId.From("test-hook"),
            Callback = (input, ct) => {
                hookExecuted = true;
                return Task.FromResult(HookResult.Success());
            }
        };

        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> { functionHook });

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };

        var results = await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        hookExecuted.Should().BeTrue();
        results.Should().HaveCount(1);
        results[0].Outcome.Should().Be(HookOutcome.Success);
    }

    [Fact]
    public async Task ExecuteHooksAsync_WithBlockingResult_ShouldStopExecution() {
        var firstHookExecuted = false;
        var secondHookExecuted = false;

        var hook1 = new FunctionHook {
            Id = HookId.From("hook-1"),
            Callback = (input, ct) => {
                firstHookExecuted = true;
                return Task.FromResult(HookResult.Blocking("error", "cmd"));
            }
        };

        var hook2 = new FunctionHook {
            Id = HookId.From("hook-2"),
            Callback = (input, ct) => {
                secondHookExecuted = true;
                return Task.FromResult(HookResult.Success());
            }
        };

        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> { hook1, hook2 });

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };

        var results = await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        firstHookExecuted.Should().BeTrue();
        secondHookExecuted.Should().BeFalse();
        results.Should().HaveCount(1);
        results[0].Outcome.Should().Be(HookOutcome.Blocking);
    }

    [Fact]
    public async Task ExecuteHooksAsync_WithConditionNotMet_ShouldSkipHook() {
        _conditionEvaluatorMock
            .Setup(e => e.EvaluateAsync(It.IsAny<string?>(), It.IsAny<HookInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var hookExecuted = false;
        var functionHook = new FunctionHook {
            Id = HookId.From("test-hook"),
            If = "Bash(git *)",
            Callback = (input, ct) => {
                hookExecuted = true;
                return Task.FromResult(HookResult.Success());
            }
        };

        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> { functionHook });

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };

        var results = await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        hookExecuted.Should().BeFalse();
        results.Should().BeEmpty();
    }

    [Fact]
    public async Task ExecuteHooksAsync_WithOnceHook_ShouldRemoveAfterExecution() {
        var hookExecuted = false;
        var functionHook = new FunctionHook {
            Id = HookId.From("once-hook"),
            Once = true,
            Callback = (input, ct) => {
                hookExecuted = true;
                return Task.FromResult(HookResult.Success());
            }
        };

        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> { functionHook });

        _sessionManagerMock
            .Setup(m => m.RemoveFunctionHookAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent>(), It.IsAny<HookId>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };

        var results = await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        hookExecuted.Should().BeTrue();
        _sessionManagerMock.Verify(
            m => m.RemoveFunctionHookAsync(SessionId.From("test-session"), HookEvent.PreToolUse, HookId.From("once-hook"), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteHooksAsync_SimplifiedOverload_ShouldWork() {
        _configManagerMock
            .Setup(m => m.GetHooksForEventAsync(It.IsAny<HookEvent>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SourcedHookConfig>());

        var results = await _orchestrator.ExecuteHooksAsync(
            HookEvent.PreToolUse,
            new Dictionary<string, JsonElement> { ["test"] = JsonElementHelper.FromString("value") },
            ShellToolNameEnumConstants.Bash,
            SessionId.From("session-1")).ToListAsync().ConfigureAwait(true);

        results.Should().BeEmpty();
        _configManagerMock.Verify(
            m => m.GetHooksForEventAsync(HookEvent.PreToolUse, ShellToolNameEnumConstants.Bash, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>TASK071-D9 — 未信任工作区跳过所有 hooks（对齐基准 shouldSkipHookDueToTrust）。</summary>
    [Fact]
    public async Task ExecuteHooksAsync_UntrustedWorkspace_SkipsAllHooks() {
        var trustMock = new Mock<ITrustFolderManager>();
        trustMock.Setup(t => t.IsTrusted(It.IsAny<string>())).Returns(false);
        var executorFactory = new HookExecutorFactory();
        executorFactory.RegisterExecutor(new FunctionHookExecutor());
        await using var orchestrator = new HookOrchestrator(
            _configManagerMock.Object, executorFactory, _sessionManagerMock.Object,
            _broadcasterMock.Object, _asyncRegistryMock.Object, _conditionEvaluatorMock.Object,
            trustMock.Object);

        var hookExecuted = false;
        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> {
                new() { Id = HookId.From("test-hook"), Callback = (_, _) => { hookExecuted = true; return Task.FromResult(HookResult.Success()); } }
            });

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };

        var results = await orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        results.Should().BeEmpty();
        hookExecuted.Should().BeFalse("未信任工作区应跳过所有 hooks");
    }

    /// <summary>TASK071-D9 — 已信任工作区正常执行 hooks。</summary>
    [Fact]
    public async Task ExecuteHooksAsync_TrustedWorkspace_ExecutesHooks() {
        var trustMock = new Mock<ITrustFolderManager>();
        trustMock.Setup(t => t.IsTrusted(It.IsAny<string>())).Returns(true);
        var executorFactory = new HookExecutorFactory();
        executorFactory.RegisterExecutor(new FunctionHookExecutor());
        await using var orchestrator = new HookOrchestrator(
            _configManagerMock.Object, executorFactory, _sessionManagerMock.Object,
            _broadcasterMock.Object, _asyncRegistryMock.Object, _conditionEvaluatorMock.Object,
            trustMock.Object);

        var hookExecuted = false;
        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> {
                new() { Id = HookId.From("test-hook"), Callback = (_, _) => { hookExecuted = true; return Task.FromResult(HookResult.Success()); } }
            });

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };

        await orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        hookExecuted.Should().BeTrue("已信任工作区应正常执行 hooks");
    }

    /// <summary>TASK071-D9 — 无 trustManager（null）正常执行 hooks（向后兼容）。</summary>
    [Fact]
    public async Task ExecuteHooksAsync_NoTrustManager_ExecutesHooks() {
        var hookExecuted = false;
        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> {
                new() { Id = HookId.From("test-hook"), Callback = (_, _) => { hookExecuted = true; return Task.FromResult(HookResult.Success()); } }
            });

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };

        await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        hookExecuted.Should().BeTrue("无 trustManager 应正常执行 hooks（向后兼容）");
    }

    /// <summary>TASK135 — PreToolUse 的 systemMessage 经统一出口进入当前回合旁白捕获。</summary>
    [Fact]
    public async Task ExecuteHooksAsync_PreToolUseSystemMessage_PublishesToCapture() {
        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> {
                new() {
                    Id = HookId.From("notice-hook"),
                    Callback = (_, _) => Task.FromResult(new HookResult {
                        Outcome = HookOutcome.Success,
                        SystemMessage = "工具前旁白"
                    })
                }
            });

        var messages = new List<string>();
        using var capture = HookSystemMessageChannel.BeginCapture(messages.Add);

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };
        await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        messages.Should().ContainSingle().Which.Should().Be("工具前旁白");
    }

    /// <summary>TASK135 — 空白 systemMessage 不投递。</summary>
    [Fact]
    public async Task ExecuteHooksAsync_BlankSystemMessage_DoesNotPublish() {
        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> {
                new() {
                    Id = HookId.From("blank-hook"),
                    Callback = (_, _) => Task.FromResult(new HookResult {
                        Outcome = HookOutcome.Success,
                        SystemMessage = "   "
                    })
                }
            });

        var messages = new List<string>();
        using var capture = HookSystemMessageChannel.BeginCapture(messages.Add);

        var input = new HookInput {
            Event = HookEvent.PostToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };
        await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        messages.Should().BeEmpty();
    }

    /// <summary>TASK135 — UserPromptSubmit 由既有两条出口处理，编排器不得再投递（防重复上屏）。</summary>
    [Fact]
    public async Task ExecuteHooksAsync_UserPromptSubmitSystemMessage_IsNotPublished() {
        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> {
                new() {
                    Id = HookId.From("prompt-hook"),
                    Callback = (_, _) => Task.FromResult(new HookResult {
                        Outcome = HookOutcome.Success,
                        SystemMessage = "不应重复"
                    })
                }
            });

        var messages = new List<string>();
        using var capture = HookSystemMessageChannel.BeginCapture(messages.Add);

        var input = new HookInput {
            Event = HookEvent.UserPromptSubmit,
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };
        await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        messages.Should().BeEmpty();
    }

    /// <summary>TASK135 — 阻塞结果也先投递旁白再 break（对齐基准 blocking 仍产出 systemMessage）。</summary>
    [Fact]
    public async Task ExecuteHooksAsync_BlockingWithSystemMessage_PublishesBeforeBreak() {
        _sessionManagerMock
            .Setup(m => m.GetSessionFunctionHooksAsync(It.IsAny<SessionId>(), It.IsAny<HookEvent?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FunctionHook> {
                new() {
                    Id = HookId.From("blocking-hook"),
                    Callback = (_, _) => Task.FromResult(new HookResult {
                        Outcome = HookOutcome.Blocking,
                        PreventContinuation = true,
                        SystemMessage = "被拦截也要提示"
                    })
                }
            });

        var messages = new List<string>();
        using var capture = HookSystemMessageChannel.BeginCapture(messages.Add);

        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse(ShellToolNameEnumConstants.Bash),
            SessionId = SessionId.From("test-session"),
            Payload = new Dictionary<string, JsonElement>()
        };
        await _orchestrator.ExecuteHooksAsync(input).ToListAsync().ConfigureAwait(true);

        messages.Should().ContainSingle().Which.Should().Be("被拦截也要提示");
    }
}