namespace JoinCode.App.Middlewares;

/// <summary>
/// UserPromptSubmit hook 执行器（TASK130-A5）— 单一实现，两个消费点共用：
/// ① 回落路径 <see cref="ChatTelemetryPreHook"/>（无主代理时走 chat 管道）；
/// ② 主代理路径 <see cref="JoinCode.Adapters.SessionController"/>（生产主链，此前完全不执行该 hook）。
/// <para>
/// 为什么必须共用：hook 的 <c>additionalContext</c> 与 <c>systemMessage</c> 过去只在 ① 被解析，
/// 而 ① 只在 <c>_mainAgent is null</c> 时跑 —— 生产主链上这两个字段从未生效（同 #53 的
/// 「声明≠消费」变体）。抽成一处，避免两条链各写一份又各自漂移。
/// </para>
/// </summary>
internal static class UserPromptSubmitHookRunner {
    /// <summary>执行结果 — Blocked 时调用方必须中止本回合（对齐基准 processUserInput 阻断语义）。</summary>
    internal sealed record Outcome(bool Blocked, string? AdditionalContext, IReadOnlyList<string> SystemNotices) {
        /// <summary>无 hook 提供者时的空结果（不阻断、无注入、无旁白）。</summary>
        internal static Outcome Empty { get; } = new(false, null, []);
    }

    /// <summary>hook 载荷运行上下文取值结果 — 任一来源不可达时对应字段为 null。</summary>
    internal sealed record HookRuntimeContext(string? EngineName, int? WindowSpan);

    /// <summary>
    /// 从 DI 容器解析当前模型名与上下文窗口 token 数；任一服务缺失或取值为空返回 null，
    /// 取值失败不抛异常、不阻断回合（hook 整体 fail-soft 语义）。
    /// </summary>
    /// <param name="services">容器（null 表示无可用容器，两项均返回 null）。</param>
    internal static HookRuntimeContext ResolveRuntimeContext(IServiceProvider? services) {
        try {
            if (services is null) return new HookRuntimeContext(null, null);

            string? engineName = null;
            var fastMode = services.GetService<IFastModeService>();
            if (fastMode is not null) {
                engineName = fastMode.IsFastModeActive && !string.IsNullOrWhiteSpace(fastMode.FastModelId)
                    ? fastMode.FastModelId
                    : fastMode.PrimaryModelId;
                if (string.IsNullOrWhiteSpace(engineName)) engineName = null;
            }

            int? windowSpan = null;
            var resolver = services.GetService<IContextWindowResolver>();
            var window = resolver?.ResolveCurrentContextWindow();
            if (window is > 0) windowSpan = window;

            return new HookRuntimeContext(engineName, windowSpan);
        } catch (Exception ex) {
            Diag.WriteLine($"[UserPromptSubmit] runtime context resolution skipped: {ex.GetType().Name}: {ex.Message}");
            return new HookRuntimeContext(null, null);
        }
    }

    /// <summary>执行 UserPromptSubmit hook；无编排器或异常一律 fail-soft 返回 <see cref="Outcome.Empty"/>。</summary>
    internal static async Task<Outcome> RunAsync(
        IHookOrchestrator? orchestrator,
        string prompt,
        SessionId sessionId,
        CancellationToken ct,
        IReadOnlyList<HookPromptAttachment>? attachments = null,
        string? engineName = null,
        int? windowSpan = null) {
        if (orchestrator is null) {
            return Outcome.Empty;
        }

        var payload = new Dictionary<string, JsonElement> {
            ["prompt"] = JsonElementHelper.FromString(prompt),
            ["session_id"] = JsonElementHelper.FromString(sessionId.Value),
        };
        Core.Hooks.UserPromptSubmitContextFields.Append(payload, attachments, engineName, windowSpan);

        var additionalContexts = new List<string>();
        var systemNotices = new List<string>();
        var blocked = false;

        await foreach (var result in orchestrator.ExecuteHooksAsync(
            HookEvent.UserPromptSubmit,
            payload,
            sessionId: sessionId,
            cancellationToken: ct).ConfigureAwait(false)) {
            if (result.Outcome == HookOutcome.Blocking || result.PreventContinuation) {
                blocked = true;
                break;
            }

            if (!string.IsNullOrEmpty(result.AdditionalContext)) {
                additionalContexts.Add(result.AdditionalContext);
            }

            // systemMessage 与 additionalContext 走不同出口：后者注入，前者只上屏
            //（对齐基准 hook_system_message attachment — 不进上下文历史）
            if (!string.IsNullOrEmpty(result.SystemMessage)) {
                systemNotices.Add(result.SystemMessage);
            }
        }

        return new Outcome(
            blocked,
            additionalContexts.Count > 0 ? string.Join(Environment.NewLine, additionalContexts) : null,
            systemNotices);
    }
}
