namespace Core.Hooks.Lifecycle;

/// <summary>
/// 子代理停止 Hook 管理器实现 — 在子代理停止前执行 SubagentStop Hook,支持阻止释放
/// 带 60 秒超时保护,超时后自动放行避免阻塞释放
/// </summary>
public sealed partial class SubagentStopHookManager : ServiceEntity, ISubagentStopHookManager {
    private readonly IHookOrchestrator _orchestrator;
    private readonly ILogger<SubagentStopHookManager>? _logger;
    private readonly ITelemetryService? _telemetryService;
    private static readonly TimeSpan HookTimeout = FeatureFlagCatalog.GetTimeSpan("SubagentStopHookManager.HookTimeoutMs");

    /// <summary>
    /// 构造函数 — 注入 Hook 编排器、可选的日志器和遥测服务
    /// </summary>
    public SubagentStopHookManager(IHookOrchestrator orchestrator, ILogger<SubagentStopHookManager>? logger = null, ITelemetryService? telemetryService = null) {
        _orchestrator = orchestrator ?? throw new ArgumentNullException(nameof(orchestrator));
        _logger = logger;
        _telemetryService = telemetryService;
    }

    /// <inheritdoc />
    public async Task<SubagentStopHookResult> OnSubagentStopAsync(SubagentStopHookContext context, CancellationToken ct = default) {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(HookTimeout);

        var payload = BuildStopPayload(context);
        var additionalData = new Dictionary<string, JsonElement>();
        var wasBlocked = false;

        try {
            await foreach (var result in _orchestrator.ExecuteHooksAsync(
                HookEvent.SubagentStop,
                payload,
                matcher: context.AgentType,
                sessionId: context.SessionId,
                cancellationToken: timeoutCts.Token).ConfigureAwait(false)) {
                if (result.Outcome == HookOutcome.Blocking) {
                    _logger?.LogInformation("SubagentStop hook blocked disposal for agent {AgentId}: {Message}",
                        context.AgentId, result.Message);

                    wasBlocked = true;
                    RecordSubagentStopHookMetrics(context.AgentType, true);
                    return SubagentStopHookResult.Block(result.Message);
                }

                if (result.PreventContinuation) {
                    wasBlocked = true;
                    RecordSubagentStopHookMetrics(context.AgentType, true);
                    return SubagentStopHookResult.Block(result.Message);
                }

                if (result.UpdatedInput != null) {
                    foreach (var kvp in result.UpdatedInput) {
                        additionalData[kvp.Key] = kvp.Value;
                    }
                }
            }
        } catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested) {
            _logger?.LogWarning("SubagentStop hook timed out after {TimeoutMs}ms for agent {AgentId}, auto-proceeding",
                HookTimeout.TotalMilliseconds, context.AgentId);
        }

        RecordSubagentStopHookMetrics(context.AgentType, wasBlocked);

        return new SubagentStopHookResult { AdditionalData = additionalData };
    }

    private static Dictionary<string, JsonElement> BuildStopPayload(SubagentStopHookContext context) {
        var payload = new Dictionary<string, JsonElement> {
            ["sessionId"] = JsonElementHelper.FromString(context.SessionId.Value),
            ["agentId"] = JsonElementHelper.FromString(context.AgentId.Value),
            ["agentType"] = JsonElementHelper.FromString(context.AgentType),
            ["isSuccess"] = JsonElementHelper.FromBoolean(context.IsSuccess),
            ["error"] = JsonElementHelper.FromString(context.Error ?? string.Empty),
            ["executionTimeMs"] = JsonElementHelper.FromInt64(context.ExecutionTimeMs ?? 0),
        };

        if (context.WorktreePath is not null) {
            payload["worktreePath"] = JsonElementHelper.FromString(context.WorktreePath);
        }

        if (context.Metadata.Count > 0) {
            payload["metadata"] = JsonSerializer.SerializeToElement(context.Metadata, HooksJsonContext.Default.DictionaryStringJsonElement);
        }

        return payload;
    }

    private void RecordSubagentStopHookMetrics(string agentType, bool blocked)
        => _telemetryService?.RecordCount("hook.subagentStop.count", new() { ["agentType"] = agentType, ["blocked"] = blocked.ToString() }, description: "SubagentStop hook execution count");
}