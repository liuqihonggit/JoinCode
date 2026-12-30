namespace Core.Context.Compact;

/// <summary>
/// 上下文交接中间件（DSG082）— 插在 Microcompact 与 SessionMemoryCompact 之间；
/// 只做编排：调用 <see cref="IContextHandoffService"/> 写文档/存档/切窗，失败时交由 Legacy 链继续。
/// </summary>
public sealed partial class ContextHandoffMiddleware : ServiceEntity, ICompactMiddleware {
    private readonly IContextHandoffService _handoffService;
    private readonly ILogger<ContextHandoffMiddleware>? _logger;

    /// <summary>
    /// 初始化 <see cref="ContextHandoffMiddleware"/> 实例。
    /// </summary>
    /// <param name="handoffService">上下文交接服务（构造期已快照实验臂模式）。</param>
    /// <param name="logger">可选日志记录器。</param>
    public ContextHandoffMiddleware(IContextHandoffService handoffService, ILogger<ContextHandoffMiddleware>? logger = null) {
        _handoffService = handoffService ?? throw new ArgumentNullException(nameof(handoffService));
        _logger = logger;
    }

    /// <inheritdoc />
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <inheritdoc />
    public async Task InvokeAsync(CompactContext context, MiddlewareDelegate<CompactContext> next, CancellationToken ct) {
        if (_handoffService.Mode == ContextHandoffMode.Legacy) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        ContextHandoffOutcome outcome;
        try {
            outcome = await _handoffService.ExecuteAsync(new ContextHandoffRequest {
                SessionId = context.Request.SessionId ?? global::JoinCode.Abstractions.Ids.SessionId.From(Core.Utils.SessionIdFactory.DefaultSessionId),
                TriggerTokens = context.PreCompactTokens,
                Trigger = context.Request.Trigger,
                Messages = context.Request.Messages,
            }, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[CTX-HANDOFF] 中间件执行交接异常，回退 Legacy 链");
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        if (outcome.WindowSwitched) {
            context.Result = new CompactResult {
                Compacted = true,
                Level = CompactLevel.ContextHandoff,
                Trigger = context.Request.Trigger,
                Summary = outcome.CheckpointDocument,
                PreCompactTokenCount = context.PreCompactTokens,
                PostCompactTokenCount = outcome.PostCompactTokens,
                MessagesRemoved = outcome.MessagesRemoved,
                MessagesPreserved = outcome.MessagesPreserved,
                Metadata = new Dictionary<string, JsonElement> {
                    ["handoffId"] = JsonElementHelper.FromString((outcome.HandoffId ?? default).Value),
                    ["archiveId"] = JsonElementHelper.FromString((outcome.ArchiveId ?? default).Value),
                    ["checkpointTokens"] = JsonElementHelper.FromInt32(outcome.CheckpointTokens),
                },
            };
            context.ConsecutiveFailures = 0;
            return;
        }

        await next(context, ct).ConfigureAwait(false);
    }
}
