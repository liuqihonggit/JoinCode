namespace Core.Query;

public sealed partial class QueryEngine {

    /// <summary>
    /// 应用聊天侧执行设置覆盖（TASK103 灰度后端）— 覆盖项优先，未提供项保持查询配置。
    /// </summary>
    /// <param name="settings">查询引擎按自身配置构造的基础设置。</param>
    /// <param name="overrides">聊天侧 ChatOptionsFactory 产物；null 表示不覆盖。</param>
    /// <returns>合并后的执行设置。</returns>
    private static ChatOptions ApplyExecutionOverrides(ChatOptions settings, ChatOptions? overrides) {
        if (overrides is null)
            return settings;

        return new ChatOptions {
            Temperature = overrides.Temperature ?? settings.Temperature,
            MaxTokens = overrides.MaxTokens ?? settings.MaxTokens,
            TopP = overrides.TopP ?? settings.TopP,
            FrequencyPenalty = overrides.FrequencyPenalty ?? settings.FrequencyPenalty,
            PresencePenalty = overrides.PresencePenalty ?? settings.PresencePenalty,
            ToolChoice = overrides.ToolChoice,
            ExtensionData = overrides.ExtensionData.Count > 0 ? overrides.ExtensionData : settings.ExtensionData,
            EffortLevel = overrides.EffortLevel ?? settings.EffortLevel,
            Verbosity = overrides.Verbosity ?? settings.Verbosity,
            ReasoningSummary = overrides.ReasoningSummary ?? settings.ReasoningSummary,
            ThinkingEnabled = overrides.ThinkingEnabled || settings.ThinkingEnabled,
            FastMode = overrides.FastMode || settings.FastMode,
            FastModelId = overrides.FastModelId ?? settings.FastModelId,
            PromptCacheKey = overrides.PromptCacheKey ?? settings.PromptCacheKey,
            ContextManagement = overrides.ContextManagement ?? settings.ContextManagement,
        };
    }

    /// <summary>
    /// 把执行设置提供者（快速模式 / effort）合并进本轮执行设置（TASK152）。
    /// <para>为什么需要：`ChatService` 路径由 `ChatOptionsFactory` 产出 `ExecutionOverrides`，
    /// 而 `-p` / SDK 路径直接调本引擎，没有任何地方把「快速模式开着」告诉请求层 —— 于是
    /// `/fast on` 在这条路径上写了配置却不产生效果（TASK150 §6.2 的实测结论）。</para>
    /// <para>快速模式需要 fast 模型才算数：只有开关没有模型时保持原样，避免把模型名换成空。</para>
    /// </summary>
    /// <param name="settings">本轮已合并聊天侧覆盖的执行设置。</param>
    /// <param name="provider">执行设置提供者；null（独立宿主/测试）时原样返回。</param>
    /// <returns>合并后的执行设置。</returns>
    internal static ChatOptions MergeProviderExecutionSettings(ChatOptions settings, IExecutionSettingsProvider? provider) {
        if (provider is null)
            return settings;

        var merged = settings;
        if (provider.FastMode && !string.IsNullOrEmpty(provider.FastModelId))
            merged = CloneExecutionSettings(merged, modelId: provider.FastModelId);

        // effort 只在没人指定时补位：显式覆盖已经写进来的值优先级更高。
        if (merged.EffortLevel is null && provider.EffortLevel != EffortLevel.Auto)
            merged = CloneExecutionSettings(merged, effortLevel: provider.EffortLevel);

        if (merged.Verbosity is null && provider.Verbosity is not null)
            merged = CloneExecutionSettings(merged, verbosity: provider.Verbosity);

        if (merged.ReasoningSummary is null && provider.ReasoningSummary is not null)
            merged = CloneExecutionSettings(merged, reasoningSummary: provider.ReasoningSummary);

        return merged;
    }

    /// <summary>延迟解析执行设置提供者 — 独立宿主没有它时返回 null，不影响既有行为。</summary>
    private IExecutionSettingsProvider? ResolveExecutionSettingsProvider()
        => _serviceProvider?.GetService<IExecutionSettingsProvider>();

    /// <summary>
    /// 复制执行设置并覆盖 effort/model — 保留延迟工具、思考开关等其余字段（旧实现重建对象时丢失）。
    /// </summary>
    /// <param name="settings">原执行设置。</param>
    /// <param name="effortLevel">推理力度覆盖；null 保持原值。</param>
    /// <param name="modelId">模型覆盖；非空时同时写入 ExtensionData["model"] 并启用 FastMode。</param>
    /// <param name="verbosity">回复详略覆盖；null 保持原值。</param>
    /// <param name="reasoningSummary">推理摘要覆盖；null 保持原值。</param>
    /// <returns>覆盖后的执行设置。</returns>
    private static ChatOptions CloneExecutionSettings(
        ChatOptions settings,
        JoinCode.Abstractions.LLM.EffortLevel? effortLevel = null,
        string? modelId = null,
        VerbosityLevel? verbosity = null,
        ReasoningSummaryMode? reasoningSummary = null) {
        var extensionData = settings.ExtensionData;
        if (!string.IsNullOrEmpty(modelId)) {
            extensionData = new Dictionary<string, System.Text.Json.JsonElement>(settings.ExtensionData) {
                ["model"] = JoinCode.Abstractions.Utils.JsonElementHelper.FromString(modelId)
            };
        }

        return new ChatOptions {
            Temperature = settings.Temperature,
            MaxTokens = settings.MaxTokens,
            TopP = settings.TopP,
            FrequencyPenalty = settings.FrequencyPenalty,
            PresencePenalty = settings.PresencePenalty,
            ToolChoice = settings.ToolChoice,
            ExtensionData = extensionData,
            EffortLevel = effortLevel ?? settings.EffortLevel,
            Verbosity = verbosity ?? settings.Verbosity,
            ReasoningSummary = reasoningSummary ?? settings.ReasoningSummary,
            ThinkingEnabled = settings.ThinkingEnabled,
            FastMode = !string.IsNullOrEmpty(modelId) || settings.FastMode,
            FastModelId = modelId ?? settings.FastModelId,
            PromptCacheKey = settings.PromptCacheKey,
            ContextManagement = settings.ContextManagement,
        };
    }


    /// <summary>
    /// 判断异常是否可重试 — 纯函数（TASK031 阶段2.1 提取为 internal 供测试）
    /// TimeoutException 可重试；HttpRequestException / TaskCanceledException 不可重试
    /// </summary>
    /// <param name="ex">异常</param>
    /// <returns>是否可重试</returns>
    internal static bool IsRetryable(Exception ex) {
        if (Environment.GetEnvironmentVariable(JccEnvVar.DisableRetry.ToValue()) is { } val &&
            (val.Equals("true", StringComparison.OrdinalIgnoreCase) || val == "1"))
            return false;
        // HttpRequestException 不重试 —
        // ResilientHttpExecutor 已在其层按 ShouldRetry/IsRetryAllowed 完成重试，
        // QueryEngine 再重试只会与底层叠加翻倍等待时间（三层重试叠加问题）
        if (ex is HttpRequestException)
            return false;
        // TaskCanceledException 不重试 —
        // 超时令牌触发后令牌已取消，重试会立即再次取消导致无限重试耗尽预算，
        // 最终返回空回复 rc=1 而非 rc=1240（Bug 29）。
        // SessionController 的 catch(OperationCanceledException) 已区分超时 vs 用户取消。
        if (ex is TaskCanceledException)
            return false;
        return ex is TimeoutException;
    }

    /// <summary>
    /// 计算重试延迟 — 纯函数（TASK031 阶段2.1 提取为 internal 供测试）
    /// 指数退避: delay * 2^(retryCount-1)，上限 MaxDelayMs
    /// </summary>
    /// <param name="retryCount">重试次数（从 1 开始）</param>
    /// <returns>延迟毫秒数</returns>
    internal int CalculateRetryDelay(int retryCount) {
        if (!_config.Retry.EnableExponentialBackoff) {
            return _config.Retry.RetryDelayMs;
        }

        // 指数退避: delay * 2^(retryCount-1)
        var delay = _config.Retry.RetryDelayMs * Math.Pow(2, retryCount - 1);
        return (int)Math.Min(delay, WorkflowConstants.Retry.MaxDelayMs);
    }

    /// <summary>
    /// 重试感知通知（TASK070 E2/DSG046 — 静默重试的感知上屏回调）：context.Options.OnRetry 非 null 时
    /// 触发（主代理路径由 AgentBase.RetryNotifier 透传）；回调异常仅记日志，不影响重试节奏。
    /// </summary>
    internal void NotifyRetry(QueryMiddlewareContext context, string reason, int attempt, int maxRetries, int delayMs) {
        var notifier = context.Options?.OnRetry;
        if (notifier is null) {
            return;
        }

        try {
            notifier(new QueryRetryNotification(reason, attempt, maxRetries, delayMs));
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[QueryEngine] OnRetry 回调异常（忽略，不影响重试）");
        }
    }
}
