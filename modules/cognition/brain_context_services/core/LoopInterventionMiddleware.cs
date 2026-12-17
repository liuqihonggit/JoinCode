namespace Core.Context;

/// <summary>
/// 干预级别状态机 — 按触发次数分类干预策略
/// </summary>
public enum InterventionLevel {
    /// <summary>无干预 — 透传事件流</summary>
    [EnumValue("none")] None,

    /// <summary>Level 1 软干预 — 注入提示词，流继续</summary>
    [EnumValue("soft")] Soft,

    /// <summary>Level 2 硬截断 — 撤回+降温度+重连</summary>
    [EnumValue("hard")] Hard,

    /// <summary>Level 3 上下文压缩 — 压缩或重置上下文</summary>
    [EnumValue("compact")] Compact
}

/// <summary>
/// 循环干预中间件 — 拦截 LoopDetected 事件，按漏斗级别执行干预策略
/// Level 1(第1~HardTruncateThreshold-1次): 软干预，注入提示词，流继续
/// Level 2(第HardTruncateThreshold~CompactThreshold-1次): 硬截断，撤回+降温度+重连
/// Level 3(第CompactThreshold次+/重连失败): 上下文压缩，无人值守
/// </summary>
public sealed partial class LoopInterventionMiddleware : ServiceEntity, IChatMiddleware {
    private readonly IChatClient _kernel;
    private readonly IChatContextManager _contextManager;
    private readonly IChatStreamChunkProcessor _chunkProcessor;
    private readonly ITaskProgressTracker? _progressTracker;
    private readonly LoopInterventionOptions _options;
    private readonly ILogger<LoopInterventionMiddleware>? _logger;


    /// <summary>
    /// 初始化循环干预中间件
    /// </summary>
    /// <param name="kernel">聊天客户端</param>
    /// <param name="contextManager">聊天上下文管理器</param>
    /// <param name="chunkProcessor">流式块处理器</param>
    /// <param name="progressTracker">任务进度追踪器（可选）</param>
    /// <param name="options">循环干预选项（可选）</param>
    /// <param name="logger">可选日志记录器</param>
    public LoopInterventionMiddleware(
        IChatClient kernel,
        IChatContextManager contextManager,
        IChatStreamChunkProcessor chunkProcessor,
        ITaskProgressTracker? progressTracker = null,
        IOptions<LoopInterventionOptions>? options = null,
        ILogger<LoopInterventionMiddleware>? logger = null) {
        _kernel = kernel;
        _contextManager = contextManager;
        _chunkProcessor = chunkProcessor;
        _progressTracker = progressTracker;
        _options = options?.Value ?? new LoopInterventionOptions();
        _logger = logger;
    }

    /// <summary>
    /// 拦截 LoopDetected 事件，按漏斗级别执行软干预/硬截断/上下文压缩策略
    /// </summary>
    /// <param name="context">中间件共享上下文</param>
    /// <param name="next">下游中间件委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>聊天流事件异步枚举</returns>
    public async IAsyncEnumerable<ChatStreamEvent> InvokeAsync(
        ChatMiddlewareContext context,
        StreamMiddlewareDelegate<ChatMiddlewareContext, ChatStreamEvent> next,
        [EnumeratorCancellation] CancellationToken ct) {
        var awarenessPrompt = BuildContextAwarenessPrompts();
        if (!string.IsNullOrEmpty(awarenessPrompt)) yield return ChatStreamEvent.SystemNotice(awarenessPrompt);
        var hasLoopDetected = false;
        var loopTriggerCount = 0;
        var hasProgressed = false;
        var effectiveTriggerCount = 0;
        await foreach (var evt in next(context, ct).ConfigureAwait(false)) {
            if (evt.Type == ChatStreamEventType.LoopDetected) {
                hasLoopDetected = true;
                loopTriggerCount = evt.LoopTriggerCount;
                context.LoopTriggerCount = loopTriggerCount;
                hasProgressed = await CheckTaskProgressAsync(context, ct).ConfigureAwait(false);
                effectiveTriggerCount = hasProgressed ? AdjustTriggerCountForProgress(loopTriggerCount) : loopTriggerCount;
                var (level, prompt, shouldBreak) = ClassifyIntervention(effectiveTriggerCount);
                _logger?.LogWarning("[LoopInterventionMiddleware] {Level} 干预，第{N}次循环触发(有效{E})，任务推进={P}", level, loopTriggerCount, effectiveTriggerCount, hasProgressed);
                yield return ChatStreamEvent.Text(prompt);
                if (shouldBreak) break;
                continue;
            }
            yield return evt;
        }
        if (!hasLoopDetected || effectiveTriggerCount < _options.HardTruncateThreshold) yield break;
        await foreach (var evt in HandleHighFrequencyLoopAsync(context, effectiveTriggerCount, ct).ConfigureAwait(false)) yield return evt;
    }

    private async IAsyncEnumerable<ChatStreamEvent> HandleHighFrequencyLoopAsync(ChatMiddlewareContext context, int effectiveTriggerCount, [EnumeratorCancellation] CancellationToken ct) {
        if (effectiveTriggerCount >= _options.CompactThreshold) {
            await foreach (var evt in YieldCompactionAsync(ct).ConfigureAwait(false)) yield return evt;
            yield break;
        }
        _logger?.LogWarning("[LoopInterventionMiddleware] 开始重连：撤回循环轮次 + 降温度 + 重新发起LLM调用");
        var retrySucceeded = false;
        for (var attempt = 0; attempt < _options.MaxRetryAttempts; attempt++) {
            var isLastAttempt = attempt == _options.MaxRetryAttempts - 1;
            var temperature = isLastAttempt ? _options.SecondChanceTemperature : _options.RetryTemperature;
            var outcome = new RetryAttemptOutcome();
            await foreach (var evt in RunRetryAttemptAsync(context, attempt, temperature, outcome, ct).ConfigureAwait(false)) yield return evt;
            if (!outcome.HasLoop) { retrySucceeded = true; yield break; }
        }
        if (!retrySucceeded) await foreach (var evt in YieldCompactionAfterRetriesAsync(ct).ConfigureAwait(false)) yield return evt;
    }

    private async IAsyncEnumerable<ChatStreamEvent> YieldCompactionAsync([EnumeratorCancellation] CancellationToken ct) {
        var warningPrompt = BuildHighFrequencyWarningPrompt();
        if (!string.IsNullOrEmpty(warningPrompt)) yield return ChatStreamEvent.Text(warningPrompt);
        await foreach (var evt in CompactAsync(ct).ConfigureAwait(false)) yield return evt;
    }

    private async IAsyncEnumerable<ChatStreamEvent> YieldCompactionAfterRetriesAsync([EnumeratorCancellation] CancellationToken ct) {
        _logger?.LogWarning("[LoopInterventionMiddleware] 重连{Max}次后仍然循环，进入Level 3上下文压缩", _options.MaxRetryAttempts);
        yield return ChatStreamEvent.Text(_options.CompactPrompt);
        await foreach (var evt in YieldCompactionAsync(ct).ConfigureAwait(false)) yield return evt;
    }

    private sealed class RetryAttemptOutcome {
        internal bool HasLoop;
    }

    private async IAsyncEnumerable<ChatStreamEvent> RunRetryAttemptAsync(ChatMiddlewareContext context, int attempt, float temperature, RetryAttemptOutcome outcome, [EnumeratorCancellation] CancellationToken ct) {
        var rewindResult = await _contextManager.RewindLastTurnAsync(ct).ConfigureAwait(false);
        _logger?.LogInformation("[LoopInterventionMiddleware] 撤回完成：移除{Count}条消息", rewindResult.RemovedCount);
        if (_options.InsertRewindAuditMark && rewindResult.Success) {
            var auditMark = $"[系统撤回: 原因=循环检测, 移除消息数={rewindResult.RemovedCount}]";
            await _contextManager.AddSystemMessageAsync(auditMark, ct).ConfigureAwait(false);
            _logger?.LogInformation("[LoopInterventionMiddleware] 已插入撤回审计标记");
        }
        var retrySettings = CreateRetrySettings(context.ExecutionSettings, temperature);
        var historySnapshot = await _contextManager.GetMessageListAsync(ct).ConfigureAwait(false);
        var chatCompletionService = _kernel.GetChatCompletionService();
        var iterState = _chunkProcessor.CreateIterationState();
        await foreach (var chunk in chatCompletionService.GetStreamEventContentsAsync(historySnapshot, retrySettings, _kernel, ct).ConfigureAwait(false)) {
            var result = _chunkProcessor.ProcessChunk(chunk, iterState);
            foreach (var evt in result.Events) {
                if (evt.Type == ChatStreamEventType.LoopDetected) {
                    outcome.HasLoop = true;
                    _logger?.LogWarning("[LoopInterventionMiddleware] 重连后仍然检测到循环，第{N}次重试失败(温度={T})", attempt + 1, temperature);
                    yield return ChatStreamEvent.Text("\n\n⚠️ 重连后仍检测到循环输出。");
                    break;
                }
                yield return evt;
            }
            if (outcome.HasLoop) break;
            if (result.Action == ChunkAction.Break) break;
            if (result.Action == ChunkAction.Continue) continue;
        }
        if (iterState.StreamUsage is not null) context.FinalUsage = iterState.StreamUsage;
        if (iterState.StreamModelId is not null) context.FinalModelId = iterState.StreamModelId;
        if (!outcome.HasLoop) {
            _logger?.LogInformation("[LoopInterventionMiddleware] 重连成功，循环已打破(温度={T})", temperature);
            if (iterState.ToolCallName is not null) yield break;
            var aiResponse = iterState.FullResponse.ToString();
            if (!string.IsNullOrEmpty(aiResponse)) await _contextManager.AddAssistantMessageAsync(aiResponse, ct).ConfigureAwait(false);
        }
    }

    private async IAsyncEnumerable<ChatStreamEvent> CompactAsync(
        [EnumeratorCancellation] CancellationToken ct) {
        string? lastUserMessage = null;

        if (_options.PreserveLastUserMessageOnReset) {
            lastUserMessage = await ExtractLastUserMessageAsync(ct).ConfigureAwait(false);
        }

        var compactResult = await _contextManager.FoldIfNeededAsync(
            _options.CompactFoldDecision, cancellationToken: ct).ConfigureAwait(false);

        if (compactResult.Folded) {
            _logger?.LogInformation("[LoopInterventionMiddleware] 上下文压缩完成，原始{Orig}条，保留头{Head}+尾{Tail}条",
                compactResult.OriginalMessageCount, compactResult.HeadMessageCount, compactResult.TailMessageCount);
            yield return ChatStreamEvent.Text(_options.CompactSuccessPrompt);
        } else {
            _logger?.LogWarning("[LoopInterventionMiddleware] 上下文压缩失败，强制撤回到起点");

            await _contextManager.RewindToStartAsync(ct).ConfigureAwait(false);

            if (lastUserMessage is not null) {
                await _contextManager.AddSystemMessageAsync(
                    "对话因循环检测已重置，以下是用户最近的需求描述：", ct).ConfigureAwait(false);
                await _contextManager.AddUserMessageAsync(lastUserMessage, cancellationToken: ct).ConfigureAwait(false);
                await _contextManager.AddSystemMessageAsync("请继续。", ct).ConfigureAwait(false);
                _logger?.LogInformation("[LoopInterventionMiddleware] 已保留最近1轮用户消息作为种子");
            }

            yield return ChatStreamEvent.Text(_options.CompactFallbackPrompt);
        }
    }

    private async Task<string?> ExtractLastUserMessageAsync(CancellationToken ct) {
        try {
            var messages = await _contextManager.GetMessageListAsync(ct).ConfigureAwait(false);
            for (var i = messages.Count - 1; i >= 0; i--) {
                if (messages[i].Role == MessageRole.User && !string.IsNullOrEmpty(messages[i].Content)) {
                    return messages[i].Content;
                }
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[LoopInterventionMiddleware] 提取最近用户消息失败");
        }

        return null;
    }

    private ChatOptions CreateRetrySettings(ChatOptions? original, float temperature) {
        return new ChatOptions {
            Temperature = temperature,
            MaxTokens = original?.MaxTokens,
            TopP = original?.TopP,
            FrequencyPenalty = original?.FrequencyPenalty,
            PresencePenalty = original?.PresencePenalty,
            ToolChoice = original?.ToolChoice ?? ToolChoice.AutoInvoke,
            DiscoveredTools = original?.DiscoveredTools,
            DeferredTools = original?.DeferredTools ?? [],
            ExtensionData = original?.ExtensionData ?? new Dictionary<string, JsonElement>(),
            EffortLevel = original?.EffortLevel,
            FastMode = original?.FastMode ?? false,
            FastModelId = original?.FastModelId,
            ContextManagement = original?.ContextManagement
        };
    }

    private async Task<bool> CheckTaskProgressAsync(ChatMiddlewareContext context, CancellationToken ct) {
        if (_progressTracker is null)
            return false;

        try {
            var hasProgressed = await _progressTracker.HasProgressedSinceLastSnapshotAsync(ct).ConfigureAwait(false);
            var currentCount = await _progressTracker.GetCompletedTodoCountAsync(ct).ConfigureAwait(false);

            context.PreviousCompletedTodoCount = context.CurrentCompletedTodoCount;
            context.CurrentCompletedTodoCount = currentCount;
            context.HasTaskProgressed = hasProgressed;

            await _progressTracker.SnapshotCurrentProgressAsync(ct).ConfigureAwait(false);

            return hasProgressed;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[LoopInterventionMiddleware] 检查任务进度失败，假定无推进");
            return false;
        }
    }

    private int AdjustTriggerCountForProgress(int loopTriggerCount) {
        return Math.Max(1, loopTriggerCount - _options.ProgressDiscount);
    }

    /// <summary>
    /// 构建高频工具强烈重复性警告提示 — Level 3 上下文压缩时，检查 ToolQuotaService 高频工具并注入警告。
    /// <para>不没收工具（那会卡住 AI），而是强烈重复提示让 AI 嫌烦主动换工具/换策略。</para>
    /// </summary>
    /// <returns>警告提示词；无高频工具时返回空字符串</returns>
    private static string BuildHighFrequencyWarningPrompt() {
        var highFreqTools = ToolQuotaService.GetHighFrequencyTools();
        if (highFreqTools.Count == 0)
            return string.Empty;
        var tools = string.Join("、", highFreqTools);
        return $"\n\n⚠️⚠️ 强烈提示：检测到高频工具 {tools}。这些工具调用过于频繁，请立即考虑改用替代工具、批量处理或调整策略。此提示将持续出现直到降低调用频率。";
    }

    /// <summary>
    /// 构建上下文感知提示 — 检查注意力涣散 + 低频诱导，在流开始时注入。
    /// <para>注意力涣散: 长时间运行+多次压缩+高错误率 → 建议写交接文档+/clear</para>
    /// <para>低频诱导: 每10分钟检查一次循环干预健康度 → 建议检查策略</para>
    /// </summary>
    /// <returns>感知提示词；无提示时返回空字符串</returns>
    private static string BuildContextAwarenessPrompts() {
        var prompt = string.Empty;

        if (AttentionFatigueDetector.IsFatigued())
            prompt += AttentionFatigueDetector.GetFatiguePrompt();

        const string inductionKey = "loop-intervention-health";
        var inductionInterval = FeatureFlagCatalog.GetTimeSpan("LoopInterventionMiddleware.InductionIntervalMs");
        if (LowFrequencyInductionService.ShouldInduce(inductionKey, inductionInterval)) {
            prompt += LowFrequencyInductionService.GetInductionPrompt(inductionKey, "循环干预健康检查");
            LowFrequencyInductionService.RecordInduction(inductionKey);
        }

        return prompt;
    }

    /// <summary>
    /// 按有效触发次数分类干预级别 — 状态机决策核心
    /// </summary>
    /// <returns>(干预级别, 注入提示词, 是否中断事件流)</returns>
    private (InterventionLevel Level, string Prompt, bool ShouldBreak) ClassifyIntervention(int effectiveTriggerCount) {
        if (effectiveTriggerCount >= _options.CompactThreshold)
            return (InterventionLevel.Compact, _options.HardTruncatePrompt, true);

        if (effectiveTriggerCount >= _options.HardTruncateThreshold)
            return (InterventionLevel.Hard, _options.HardTruncatePrompt, true);

        return (InterventionLevel.Soft, _options.SoftIntervenePrompt, false);
    }
}