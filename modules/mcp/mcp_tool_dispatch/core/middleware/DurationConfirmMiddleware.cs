namespace McpToolRegistry;

/// <summary>
/// 时长参数单位防错门卫中间件（ADR 0216）— 插入 tool-execution-pipeline，
/// 位于 ArgumentRepairMiddleware 之后、SchemaValidationMiddleware 之前：
/// <para>
/// 1. 先消费掉 <c>duration_confirm_hash</c>（第二轮回传码），避免它触发 schema unknown-field；
/// 2. 把 JsonElement 参数适配成字符串字典，交给共享 <see cref="DurationConfirmGuard"/> 判定；
/// 3. 门卫要求确认/漂移 → 短路为带客观换算事实与确认码的结构化错误（不污染权限拒绝语义）。
/// </para>
/// 门卫是纯逻辑唯一真相，CLI local 路径调用同一实例，口径一致。
/// </summary>
public sealed partial class DurationConfirmMiddleware : ServiceEntity, IToolExecutionMiddleware {
    private readonly ILogger<DurationConfirmMiddleware> _logger;

    /// <summary>构造时长防错中间件 — 注入日志记录器。</summary>
    /// <param name="logger">日志记录器。</param>
    public DurationConfirmMiddleware(ILogger<DurationConfirmMiddleware> logger) {
        _logger = logger;
    }

    /// <summary>执行时长防错判定：拦截则短路为结构化错误，否则进入下一层。</summary>
    /// <param name="context">工具执行上下文。</param>
    /// <param name="next">下一层中间件委托。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>表示异步操作的任务。</returns>
    public async Task InvokeAsync(
        ToolExecutionContext context,
        MiddlewareDelegate<ToolExecutionContext> next,
        CancellationToken ct) {
        if (!DurationConfirmGuard.HasDurationParameters(context.ToolName)) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        // 先摘出回传确认码，并从参数中移除（不进 schema 校验、不传给 handler）。
        var providedHash = ExtractAndRemoveConfirmHash(context.Arguments);

        var stringArgs = context.Arguments.ToDictionary(
            static kvp => kvp.Key,
            static kvp => JsonValueToString(kvp.Value),
            StringComparer.OrdinalIgnoreCase);

        var decision = DurationConfirmGuard.Evaluate(context.ToolName, stringArgs, providedHash);
        if (decision.ShouldBlock) {
            // 取消是受控的正常结局（AI 回传取消码主动作废），不是故障：不标 Span Error、日志降级为 Information。
            var isCancel = decision.Decision == DurationConfirmVerdict.Cancelled;
            if (isCancel) {
                _logger.LogInformation("Tool {ToolName} duration confirm cancelled by agent", context.ToolName);
            } else {
                _logger.LogWarning("Tool {ToolName} duration confirm guard blocked: {Verdict}",
                    context.ToolName, decision.Decision);
                context.Span?.SetStatus(TelemetryStatusCode.Error, "Duration confirm required");
            }
            context.Result = ToolErrorJsonBuilder.ToToolResult(
                isCancel ? ToolErrorType.Cancelled : ToolErrorType.SchemaValidation,
                decision.Message ?? "时长参数需要二次确认。",
                context.ToolName,
                errorCode: isCancel
                    ? ToolErrorCode.DurationConfirmCancelled
                    : ToolErrorCode.DurationConfirmRequired);
            return;
        }

        await next(context, ct).ConfigureAwait(false);
    }

    private static string? ExtractAndRemoveConfirmHash(Dictionary<string, JsonElement> arguments) {
        foreach (var key in arguments.Keys.ToList()) {
            if (!string.Equals(key, DurationConfirmGuard.ConfirmHashParameter, StringComparison.OrdinalIgnoreCase)) {
                continue;
            }
            var value = JsonValueToString(arguments[key]);
            arguments.Remove(key);
            return value;
        }
        return null;
    }

    private static string JsonValueToString(JsonElement element) => element.ValueKind switch {
        JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonValueKind.Undefined or JsonValueKind.Null => string.Empty,
        _ => element.GetRawText(),
    };
}
