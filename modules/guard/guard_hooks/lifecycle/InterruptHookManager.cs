namespace Core.Hooks.Lifecycle;

/// <summary>Interrupt Hook 管理器实现 — 通过 IHookOrchestrator 执行 Interrupt Hook（对齐 Claude Code 2.1.335）</summary>
public sealed partial class InterruptHookManager : ServiceEntity, IInterruptHookManager {
    private readonly IHookOrchestrator _orchestrator;
    private readonly ILogger<InterruptHookManager>? _logger;

    /// <summary>构造函数 — 注入 Hook 编排器与可选日志器</summary>
    /// <param name="orchestrator">Hook 编排器。</param>
    /// <param name="logger">日志记录器（可选）。</param>
    public InterruptHookManager(IHookOrchestrator orchestrator, ILogger<InterruptHookManager>? logger = null) {
        _orchestrator = orchestrator ?? throw new ArgumentNullException(nameof(orchestrator));
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task OnInterruptAsync(InterruptHookContext context, CancellationToken ct = default) {
        var payload = BuildPayload(context);
        await foreach (var result in _orchestrator.ExecuteHooksAsync(
            HookEvent.Interrupt,
            payload,
            sessionId: context.SessionId,
            cancellationToken: ct).ConfigureAwait(false)) {
            if (!string.IsNullOrEmpty(result.SystemMessage)) {
                _logger?.LogInformation("Interrupt hook message for session {SessionId}: {Message}",
                    context.SessionId, result.SystemMessage);
            }
        }
    }

    /// <summary>构建 Interrupt Hook 载荷 — source / reason 字段只在 InterruptHookReason 子开关开时附带</summary>
    /// <param name="context">中断上下文。</param>
    /// <returns>载荷字典。</returns>
    public static Dictionary<string, JsonElement> BuildPayload(InterruptHookContext context) {
        var payload = new Dictionary<string, JsonElement> {
            ["sessionId"] = JsonElementHelper.FromString(context.SessionId.Value)
        };
        if (JccFeatureFlags.InterruptHookReasonEnabled) {
            payload["source"] = JsonElementHelper.FromString(context.Source);
            payload["reason"] = JsonElementHelper.FromString(context.Reason ?? string.Empty);
        }
        return payload;
    }
}
