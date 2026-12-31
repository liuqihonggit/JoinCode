
namespace Core.Hooks;

/// <summary>
/// 钩子编排器内部接口（扩展 Abstractions.IHookOrchestrator，增加管理方法）
/// </summary>
public interface IHookOrchestratorInternal : IHookOrchestrator {
    /// <summary>
    /// 注册钩子执行器
    /// </summary>
    void RegisterExecutor(IHookExecutor executor);

    /// <summary>
    /// 注册配置提供者
    /// </summary>
    void RegisterConfigurationProvider(HookSource source, IHookConfigurationProvider provider);
}

/// <summary>
/// 钩子编排器实现
/// </summary>
public sealed partial class HookOrchestrator : ServiceEntity, IHookOrchestratorInternal {
    private readonly IHookConfigurationManager _configurationManager;
    private readonly IHookExecutorFactory _executorFactory;
    private readonly ISessionHookManagerInternal _sessionHookManager;
    private readonly IHookEventBroadcaster _eventBroadcaster;
    private readonly IAsyncHookRegistry _asyncHookRegistry;
    private readonly IHookConditionEvaluator _conditionEvaluator;
    private readonly ITrustFolderManager? _trustFolderManager;
    private readonly IHookFailureSink? _failureSink;
    private readonly ILogger<HookOrchestrator>? _logger;

    /// <summary>
    /// 构造函数 — 注入配置管理器、执行器工厂、会话钩子管理器、事件广播器、异步钩子注册表、条件求值器与日志记录器
    /// </summary>
    /// <param name="configurationManager">钩子配置管理器</param>
    /// <param name="executorFactory">钩子执行器工厂</param>
    /// <param name="sessionHookManager">会话钩子管理器</param>
    /// <param name="eventBroadcaster">钩子事件广播器</param>
    /// <param name="asyncHookRegistry">异步钩子注册表</param>
    /// <param name="conditionEvaluator">钩子条件求值器</param>
    /// <param name="trustFolderManager">可选的工作区信任管理器（TASK071-D9 — null = 不检查 trust，对齐基准 shouldSkipHookDueToTrust）</param>
    /// <param name="logger">可选的日志记录器</param>
    /// <param name="failureSink">可选的钩子失败汇聚点（ADR 0217 — 只上报失败，不打开高噪声事件流）</param>
    public HookOrchestrator(
        IHookConfigurationManager configurationManager,
        IHookExecutorFactory executorFactory,
        ISessionHookManagerInternal sessionHookManager,
        IHookEventBroadcaster eventBroadcaster,
        IAsyncHookRegistry asyncHookRegistry,
        IHookConditionEvaluator conditionEvaluator,
        ITrustFolderManager? trustFolderManager = null,
        ILogger<HookOrchestrator>? logger = null,
        IHookFailureSink? failureSink = null) {
        _configurationManager = configurationManager;
        _executorFactory = executorFactory;
        _sessionHookManager = sessionHookManager;
        _eventBroadcaster = eventBroadcaster;
        _asyncHookRegistry = asyncHookRegistry;
        _conditionEvaluator = conditionEvaluator;
        _trustFolderManager = trustFolderManager;
        _logger = logger;
        _failureSink = failureSink;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<HookResult> ExecuteHooksAsync(
        HookInput input,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        // TASK071-D9 — trust 门禁（对齐基准 shouldSkipHookDueToTrust）：
        // 交互模式下未信任工作区跳过所有 hooks（安全：防未信任工作区执行任意 hook 命令）
        if (ShouldSkipDueToTrust()) {
            _logger?.LogDebug("Skipping hooks for event {Event} — workspace not trusted", input.Event);
            yield break;
        }

        var hookId = HookId.New();

        _logger?.LogDebug(
            "Executing hooks for event {Event}, matcher={Matcher}",
            input.Event,
            input.Matcher);

        _eventBroadcaster.BroadcastStarted(hookId, $"hook-{input.Event}", input.Event);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var hasResult = false;

        await foreach (var result in ExecuteHooksInternalAsync(input, cancellationToken)) {
            // TASK135 — 统一旁白出口：任一事件产出的 systemMessage 在 yield 前投递，调用方因 Blocking
            // 提前 break 也不会漏掉（对齐基准 hooks.ts:2770-2780 的 hook_system_message 语义）。
            PublishSystemMessageSafely(input.Event, result.SystemMessage);
            hasResult = true;
            yield return result;

            if (result.PreventContinuation ||
                result.Outcome == HookOutcome.Blocking) {
                break;
            }
        }

        stopwatch.Stop();

        _eventBroadcaster.BroadcastResponse(new BroadcastContext {
            HookId = hookId,
            HookName = $"hook-{input.Event}",
            HookEvent = input.Event,
            Output = hasResult ? AsyncHookProcessStatusEnumConstants.Completed : null,
            Stdout = null,
            Stderr = null,
            ExitCode = hasResult ? 0 : null,
            Outcome = HookExecutionOutcome.Success,
            Duration = stopwatch.Elapsed
        });
    }

    /// <inheritdoc />
    public IAsyncEnumerable<HookResult> ExecuteHooksAsync(
        HookEvent hookEvent,
        Dictionary<string, JsonElement> payload,
        string? matcher = null,
        SessionId? sessionId = null,
        CancellationToken cancellationToken = default) {
        var input = new HookInput {
            Event = hookEvent,
            Matcher = matcher,
            SessionId = sessionId,
            Payload = payload
        };

        return ExecuteHooksAsync(input, cancellationToken);
    }

    /// <summary>TASK135 — 旁白投递 fail-soft：消费者异常只记录日志，不影响 hook 结果与后续 hook。
    /// 空白消息与 UserPromptSubmit（既有出口）由 <see cref="HookSystemMessageChannel.Publish"/> 直接跳过。</summary>
    private void PublishSystemMessageSafely(HookEvent hookEvent, string? systemMessage) {
        if (string.IsNullOrWhiteSpace(systemMessage)) {
            return;
        }

        try {
            HookSystemMessageChannel.Publish(hookEvent, systemMessage);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "hook systemMessage 旁白投递失败：event={Event}", hookEvent);
        }
    }

    /// <summary>TASK071-D9 — trust 门禁判定（对齐基准 shouldSkipHookDueToTrust）：
    /// _trustFolderManager 为 null = 不检查（向后兼容）；非 null 且当前工作区未信任 = 跳过所有 hooks。</summary>
    private bool ShouldSkipDueToTrust() {
        if (_trustFolderManager is null) {
            return false;
        }

        var cwd = Environment.CurrentDirectory;
        return !_trustFolderManager.IsTrusted(cwd);
    }

    private async IAsyncEnumerable<HookResult> ExecuteHooksInternalAsync(
        HookInput input,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var (allHooks, functionHooks) = await LoadHooksAsync(input, cancellationToken).ConfigureAwait(false);

        foreach (var hookConfig in allHooks) {
            if (cancellationToken.IsCancellationRequested) {
                yield break;
            }

            var result = await ExecuteSingleHookAsync(hookConfig.Command, input, cancellationToken).ConfigureAwait(false);

            if (result != null) {
                yield return result;

                if (result.PreventContinuation ||
                    result.Outcome == HookOutcome.Blocking) {
                    yield break;
                }
            }
        }

        foreach (var functionHook in functionHooks) {
            if (cancellationToken.IsCancellationRequested) {
                yield break;
            }

            var result = await ExecuteSingleHookAsync(functionHook, input, cancellationToken).ConfigureAwait(false);

            if (result != null) {
                yield return result;

                if (functionHook.Once == true && input.SessionId != null) {
                    await _sessionHookManager.RemoveFunctionHookAsync(
                        input.SessionId.Value,
                        input.Event,
                        functionHook.Id,
                        cancellationToken).ConfigureAwait(false);
                }

                if (result.PreventContinuation ||
                    result.Outcome == HookOutcome.Blocking) {
                    yield break;
                }
            }
        }
    }

    private async Task<(List<SourcedHookConfig> AllHooks, List<FunctionHook> FunctionHooks)> LoadHooksAsync(
        HookInput input, CancellationToken cancellationToken) {
        var configHooks = await _configurationManager.GetHooksForEventAsync(
            input.Event,
            input.Matcher,
            cancellationToken).ConfigureAwait(false);

        var sessionHooks = input.SessionId != null
            ? await _sessionHookManager.GetSessionHooksAsync(
                input.SessionId.Value,
                input.Event,
                cancellationToken).ConfigureAwait(false)
            : new List<SourcedHookConfig>();

        var allHooks = configHooks
            .Concat(sessionHooks)
            .OrderBy(h => h.Source.GetPriority())
            .ToList();

        var functionHooks = input.SessionId != null
            ? await _sessionHookManager.GetSessionFunctionHooksAsync(
                input.SessionId.Value,
                input.Event,
                cancellationToken).ConfigureAwait(false)
            : new List<FunctionHook>();

        _logger?.LogDebug(
            "Found {ConfigCount} config hooks, {SessionCount} session hooks, {FunctionCount} function hooks for event {Event}",
            configHooks.Count,
            sessionHooks.Count,
            functionHooks.Count,
            input.Event);

        return (allHooks, functionHooks);
    }

    private async Task<HookResult?> ExecuteSingleHookAsync(
        HookCommand hook,
        HookInput input,
        CancellationToken cancellationToken) {
        try {
            if (!await EvaluateConditionAsync(hook.If, input, cancellationToken).ConfigureAwait(false)) {
                _logger?.LogDebug(
                    "Skipping hook {HookType} due to condition: {Condition}",
                    hook.Type,
                    hook.If);
                return null;
            }

            var executor = _executorFactory.GetExecutor(hook.Type);

            _logger?.LogDebug(
                "Executing {HookType} hook: {HookDisplay}",
                hook.Type,
                hook.GetDisplayText());

            var result = await executor.ExecuteAsync(hook, input, cancellationToken).ConfigureAwait(false);

            _logger?.LogDebug(
                "Hook {HookType} completed with outcome {Outcome}",
                hook.Type,
                result.Outcome);

            return CompleteHookResult(hook, input, result);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogError(
                ex,
                "Failed to execute hook {HookType}",
                hook.Type);

            return CompleteHookResult(hook, input, HookResult.NonBlockingError(
                error: ex.Message,
                message: $"Hook execution failed: {ex.Message}"));
        }
    }

    /// <summary>TASK407 — 失败升格（<c>onFailure: block</c>）后按最终结果上报失败汇聚点。</summary>
    private HookResult CompleteHookResult(HookCommand hook, HookInput input, HookResult result) {
        var promoted = HookFailureBlocking.Promote(hook, result);
        if (promoted.Outcome != result.Outcome) {
            _logger?.LogWarning(
                "[HookFailureBlock] 钩子 {HookDisplay} 执行失败，按 onFailure=block 升格为阻断：{Reason}",
                hook.GetDisplayText(),
                result.Message);
        }

        if (promoted.Outcome is HookOutcome.Blocking or HookOutcome.NonBlockingError or HookOutcome.Cancelled) {
            _failureSink?.Report(new HookFailureRecord(
                hook.GetDisplayText(),
                input.Event,
                promoted.Outcome,
                promoted.Message ?? promoted.BlockingError?.BlockingError,
                DateTimeOffset.UtcNow));
        }

        return promoted;
    }

    private async Task<bool> EvaluateConditionAsync(
        string? condition,
        HookInput input,
        CancellationToken cancellationToken) {
        return await _conditionEvaluator.EvaluateAsync(condition, input, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void RegisterExecutor(IHookExecutor executor) {
        _executorFactory.RegisterExecutor(executor);
    }

    /// <inheritdoc />
    public void RegisterConfigurationProvider(HookSource source, IHookConfigurationProvider provider) {
        (_configurationManager as HookConfigurationManager)?.RegisterProvider(source, provider);
    }

    /// <inheritdoc />
    public void RegisterHookEventHandler(Action<HookExecutionEvent> handler) {
        _eventBroadcaster.RegisterHandler(handler);
    }

    /// <inheritdoc />
    public void UnregisterHookEventHandler(Action<HookExecutionEvent> handler) {
        _eventBroadcaster.UnregisterHandler(handler);
    }
}