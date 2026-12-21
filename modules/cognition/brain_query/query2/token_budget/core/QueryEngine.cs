namespace Core.Query;


/// <summary>
/// QueryEngine - 查询引擎，处理AI对话和工具调用
/// 参考 TS 原版的QueryEngine实现
/// 可选依赖通过 IQueryMiddleware 中间件管道注入，构造函数仅保留核心依赖
/// </summary>
public sealed partial class QueryEngine : ServiceEntity, IQueryEngine {
    private readonly IChatClient _kernel;
    private readonly IToolRegistry _toolRegistry;
    private readonly IToolExecutionGateway? _toolExecutionGateway;
    private readonly ILogger<QueryEngine>? _logger;
    private readonly QueryEngineConfig _config;
    private readonly IServiceProvider? _serviceProvider;
    private readonly ILoggerFactory? _loggerFactory;
    private readonly Lazy<MiddlewarePipeline<QueryMiddlewareContext>> _pipeline;
    private readonly Lazy<ToolExecutionPolicy> _executionPolicy;
    private readonly bool _allBackground;
    private readonly TimeSpan _allBackgroundEagerWait;
    private readonly TimeSpan _controlToolBudget;
    private readonly IToolPermissionManager? _permissionManager;

    /// <summary>收尾前必达事件回灌上限 — 防止感知事件把循环永久卡在收尾前。</summary>
    private static readonly int MaxPerceptionMustDeliverRounds = FeatureFlagCatalog.GetInt("PerceptionSession.MaxMustDeliverRounds");

    /// <summary>
    /// DI 构造函数 — 查询管道通过 IServiceProvider 延迟解析，避免在构造期
    /// 实例化管道中间件导致循环依赖
    /// （IdleReminderMiddleware → IToolIdleReminderService → ITodoService →
    ///   ITaskRuntime → IWorkflowTaskExecutor → IAgentLifecycleManager → IQueryEngine → ♾️）
    /// </summary>
    /// <param name="kernel">LLM 客户端</param>
    /// <param name="toolRegistry">工具注册表</param>
    /// <param name="configOptions">查询引擎配置选项</param>
    /// <param name="serviceProvider">服务提供者（用于延迟解析中间件）</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="loggerFactory">日志工厂</param>
    /// <param name="toolExecutionGateway">工具执行网关（可选）</param>
    /// <param name="permissionManager">权限管理器（可选；用于权限敏感模式的前台预检）</param>
    public QueryEngine(
        IChatClient kernel,
        IToolRegistry toolRegistry,
        IOptions<QueryEngineConfig> configOptions,
        IServiceProvider? serviceProvider = null,
        ILogger<QueryEngine>? logger = null,
        ILoggerFactory? loggerFactory = null,
        IToolExecutionGateway? toolExecutionGateway = null,
        IToolPermissionManager? permissionManager = null) {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        _toolRegistry = toolRegistry ?? throw new ArgumentNullException(nameof(toolRegistry));
        _toolExecutionGateway = toolExecutionGateway;
        _permissionManager = permissionManager ?? serviceProvider?.GetService<IToolPermissionManager>();
        _config = configOptions?.Value ?? new QueryEngineConfig();
        _serviceProvider = serviceProvider;
        _logger = logger;
        _loggerFactory = loggerFactory;
        _pipeline = new Lazy<MiddlewarePipeline<QueryMiddlewareContext>>(BuildPipeline, LazyThreadSafetyMode.ExecutionAndPublication);
        // 启动诊断：生命周期状态机开关必须有据可查（AGENTS.md §3.2-10）。
        Diag.WriteLine($"[TOOL-STATE] lifecycleFsm={JccFeatureFlags.ToolLifecycleEnabled}");
        // 执行位注册表以内嵌资源为唯一事实源：解析一次、全局复用（组级默认 + 工具级覆盖 + 工具→组索引）。
        _executionPolicy = new Lazy<ToolExecutionPolicy>(
            () => NodeManifestLoader.LoadExecutionPolicyWithToolIndexFromResources(),
            LazyThreadSafetyMode.ExecutionAndPublication);
        _allBackground = JccFeatureFlags.AllBackgroundEnabled;
        _allBackgroundEagerWait = TimeSpan.FromMilliseconds(Math.Max(0, _config.AllBackgroundEagerWaitMs));
        _controlToolBudget = TimeSpan.FromMilliseconds(Math.Max(100, _config.ControlToolBudgetMs));
        Diag.WriteLine($"[TOOL-STATE] allBackground={_allBackground} eagerWaitMs={_config.AllBackgroundEagerWaitMs} controlBudgetMs={_config.ControlToolBudgetMs}");
    }

    /// <summary>
    /// 优先使用宿主装配的查询管道；独立宿主才从本地 DI 集合构建。
    /// </summary>
    private MiddlewarePipeline<QueryMiddlewareContext> BuildPipeline() {
        if (_serviceProvider?.GetService<MiddlewarePipeline<QueryMiddlewareContext>>() is { } composed) {
            return composed;
        }

        var allMiddlewares = new List<IMiddleware<QueryMiddlewareContext>>();
        if (_serviceProvider is not null) {
            var middlewares = _serviceProvider.GetService<IEnumerable<IQueryMiddleware>>();
            if (middlewares is not null)
                allMiddlewares.AddRange(middlewares);
        }
        allMiddlewares.Add(QueryCoreMiddleware.Instance);
        return _loggerFactory is not null
            ? new PipelineBuilder<QueryMiddlewareContext>()
                .WithLoggingScope(_loggerFactory)
                .UseRange(allMiddlewares)
                .Build()
            : new MiddlewarePipeline<QueryMiddlewareContext>(allMiddlewares);
    }

    /// <summary>
    /// 创建带默认配置的QueryEngine（无 DI 中间件，用于测试/非 DI 场景）
    /// </summary>
    /// <param name="options">创建参数</param>
    /// <returns>QueryEngine 实例</returns>
    public static QueryEngine Create(QueryEngineOptions options) {
        ArgumentNullException.ThrowIfNull(options);

        return new QueryEngine(
            options.Kernel,
            options.ToolRegistry,
            Microsoft.Extensions.Options.Options.Create(options.Config ?? new QueryEngineConfig()),
            serviceProvider: null,
            logger: options.Logger);
    }

    /// <summary>
    /// 执行查询
    /// </summary>
    /// <param name="userInput">用户输入</param>
    /// <param name="chatHistory">对话历史</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>查询流块异步枚举</returns>
    public async IAsyncEnumerable<QueryStreamChunk> QueryAsync(
        string userInput,
        MessageList chatHistory,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) {
        await foreach (var chunk in QueryAsync(userInput, chatHistory, options: null, cancellationToken).ConfigureAwait(false)) {
            yield return chunk;
        }
    }

    /// <summary>
    /// 执行查询（带工具过滤选项）
    /// </summary>
    /// <param name="userInput">用户输入</param>
    /// <param name="chatHistory">对话历史</param>
    /// <param name="options">查询选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>查询流块异步枚举</returns>
    public async IAsyncEnumerable<QueryStreamChunk> QueryAsync(
        string userInput,
        MessageList chatHistory,
        QueryOptions? options,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) {
        var context = new QueryMiddlewareContext {
            UserInput = userInput,
            ChatHistory = chatHistory,
            Options = options,
            Config = _config,
            Kernel = _kernel,
            ToolRegistry = _toolRegistry,
            Logger = _logger,
            ExecuteCoreAsync = ExecuteCoreLoopAsync,
        };

        chatHistory.AddUserMessage(userInput);
        _logger?.LogInformation("[QueryEngine] 开始处理查询: {Input}", userInput);

        // TASK071 query2-④ — 预算注入（对齐 TS taskBudget）：Options.TokenBudget 为正则向预算管理器分配，
        // 驱动 ConsumeTokens/HistorySnip 链（旧 AllocateBudgetAsync 零调用 → GetRemaining 恒 MaxValue → 裁剪死代码）
        if (options?.TokenBudget is > 0 && _serviceProvider?.GetService<ITokenBudgetManager>() is { } budgetManager) {
            await budgetManager.AllocateBudgetAsync(options.TokenBudget.Value, cancellationToken).ConfigureAwait(false);
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var producer = ProduceOutputAsync(context, lifetime.Token);
        var drained = false;
        try {
            // 等生产者关闭通道再结束，确保取消时历史补写已完成。
            await foreach (var chunk in context.OutputReader.ReadAllAsync().ConfigureAwait(false))
                yield return chunk;
            drained = true;
        } finally {
            await FinishOutputAsync(producer, lifetime, drained, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>管道离开时关闭输出以唤醒读者；原异常由生产者任务保留。</summary>
    private async Task ProduceOutputAsync(QueryMiddlewareContext context, CancellationToken ct) {
        try {
            await _pipeline.Value.ExecuteAsync(context, ct).ConfigureAwait(false);
        } finally {
            context.CompleteOutput();
        }
    }

    /// <summary>提前退出时停止并等待生产者；正常消费时传播原生异常或取消。</summary>
    private static async Task FinishOutputAsync(Task producer, CancellationTokenSource lifetime, bool drained, CancellationToken callerToken) {
        var stoppedByReader = !drained && !producer.IsCompleted && !callerToken.IsCancellationRequested;
        if (stoppedByReader)
            await lifetime.CancelAsync().ConfigureAwait(false);

        try {
            await producer.ConfigureAwait(false);
        } catch (OperationCanceledException) when (stoppedByReader && !callerToken.IsCancellationRequested) {
            // 主动停止枚举不是调用方取消；等待生产者收尾后正常释放。
        }
    }

    /// <summary>
    /// 核心执行循环 — 由 QueryCoreMiddleware 调用
    /// <para>Stop hook 回灌上限由 <see cref="QueryEngineConfig.MaxStopHookReplyRounds"/> 提供
    ///（TASK071 query2-③ 防阻断/回灌死循环烧钱；TASK102 后续从硬编码改为可配）。</para>
    /// </summary>
    private async Task ExecuteCoreLoopAsync(QueryMiddlewareContext context, CancellationToken cancellationToken) {
        var loopState = new QueryLoopStateMachine();
        loopState.Transit(QueryLoopOperation.BeginQuery);
        var perception = await CreatePerceptionSessionAsync(context, cancellationToken).ConfigureAwait(false);
        try {
            await ExecuteCoreLoopCoreAsync(context, cancellationToken, loopState, perception).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            if (!loopState.IsTerminal) {
                loopState.Transit(QueryLoopOperation.Cancel);
            }
            throw;
        } catch (Exception) {
            if (!loopState.IsTerminal) {
                loopState.Transit(QueryLoopOperation.Fail);
            }
            throw;
        }
    }

    /// <summary>
    /// 核心循环主体 — 状态迁移经 <see cref="QueryLoopStateMachine"/> 唯一入口（ADR 0217）。
    /// </summary>
    private async Task ExecuteCoreLoopCoreAsync(
        QueryMiddlewareContext context,
        CancellationToken cancellationToken,
        QueryLoopStateMachine loopState,
        PerceptionSession? perception) {
        var acc = new CoreLoopAccumulator();
        // TASK102/TASK132 轮次闸门：状态机单源（计数器 + 推荐 + 熔断 + 完成终验）与已拦截收尾次数
        var roundGateSession = new RoundGateSession(RoundGatePolicy.ReadStrictMode());
        var requireRoundGate = context.Options is { RequireRoundGate: true }
            && context.Options.IsToolAllowed(RoundGatePolicy.ToolName);
        // TASK103 循环检测归一 — 唯一循环实现内建检测，ChatService/mainAgent 路径同时生效
        var loopDetection = context.Options?.LoopDetectionStrategy;

        while (context.TotalToolCalls < _config.MaxToolCallIterations) {
            cancellationToken.ThrowIfCancellationRequested();
            acc.TotalTurns++;
            if (await PrepareTurnAsync(context, cancellationToken, loopState, perception).ConfigureAwait(false)) break;

            var iterationResult = await RunIterationWithRetryAsync(context, cancellationToken, loopState, acc).ConfigureAwait(false);
            if (iterationResult is null) {
                loopState.Transit(QueryLoopOperation.Fail);
                context.PublishOutput(QueryChunkFactory.BuildRetryExhaustedErrorChunk(_config.Retry.MaxRetries));
                return;
            }
            // 把 LLM 输出交给感知源：人类意图等语义字段由模型填写，主机不代填（DSG075）。
            perception?.ObserveModelOutput(iterationResult.Content);
            ApplyIterationUsage(context, iterationResult, acc);
            foreach (var hook in context.AfterLlmCallHooks) {
                await hook(context, cancellationToken).ConfigureAwait(false);
            }
            // 异常输出已注入纠正提示词 — 不进入收尾判定，直接下一轮重试
            if (iterationResult.RequestsAnotherTurn) {
                loopState.Transit(QueryLoopOperation.NextIteration);
                continue;
            }

            if (iterationResult.ToolCalls.Count == 0) {
                var outcome = await ProcessNoToolCallsAsync(context, cancellationToken, loopState, perception,
                    iterationResult, acc, roundGateSession, requireRoundGate, loopDetection).ConfigureAwait(false);
                if (outcome == NoToolOutcome.Continue) continue;
                if (outcome == NoToolOutcome.StopLoop) return;
                return;
            }

            var toolOutcome = await ExecuteToolCallsForIterationAsync(context, cancellationToken, loopState,
                iterationResult, acc, loopDetection, roundGateSession, perception).ConfigureAwait(false);
            if (toolOutcome == ToolIterationOutcome.ReturnImmediately) return;
            if (toolOutcome == ToolIterationOutcome.BreakLoop) break;
        }

        if (!loopState.IsTerminal) loopState.Transit(QueryLoopOperation.Fail);
        _logger?.LogWarning("[QueryEngine] 达到最大工具调用次数限制: {Max}", _config.MaxToolCallIterations);
        context.PublishOutput(QueryChunkFactory.BuildMaxIterationErrorChunk(_config.MaxToolCallIterations));
    }

    private sealed class CoreLoopAccumulator {
        internal int RetryCount;
        internal int TotalInputTokens;
        internal int TotalOutputTokens;
        internal int TotalCacheRead;
        internal int TotalCacheCreation;
        internal int TotalReasoning;
        internal int StopHookReplies;
        internal int PerceptionMustDeliverRounds;
        internal int TotalTurns;
        internal int RoundGateRejections;
        internal int LoopWarningCount;
        internal string LastToolSignature = string.Empty;
        internal int RepeatedToolCount;

        internal void AddUsage(TokenUsage usage) {
            TotalInputTokens += usage.PromptTokens;
            TotalOutputTokens += usage.CompletionTokens;
            TotalCacheRead += usage.CacheReadInputTokens;
            TotalCacheCreation += usage.CacheCreationInputTokens;
            TotalReasoning += usage.ReasoningTokens;
        }

        internal TokenUsage? BuildUsage() => (TotalInputTokens > 0 || TotalOutputTokens > 0)
            ? new JoinCode.Abstractions.LLM.Chat.TokenUsage {
                PromptTokens = TotalInputTokens,
                CompletionTokens = TotalOutputTokens,
                CacheReadInputTokens = TotalCacheRead,
                CacheCreationInputTokens = TotalCacheCreation,
                ReasoningTokens = TotalReasoning,
            }
            : null;
    }

    private async Task<bool> PrepareTurnAsync(
        QueryMiddlewareContext context, CancellationToken cancellationToken,
        QueryLoopStateMachine loopState, PerceptionSession? perception) {
        // 迭代开始回调（TASK103 — ChatService 查询后端步首注入 steer 输入）
        if (context.Options?.OnIterationStart is { } onIterationStart) {
            await onIterationStart(context.ChatHistory, cancellationToken).ConfigureAwait(false);
        }
        foreach (var hook in context.BeforeIterationHooks) {
            await hook(context, cancellationToken).ConfigureAwait(false);
        }
        if (context.ShouldStop) {
            loopState.Transit(QueryLoopOperation.Fail);
            return true;
        }
        // 感知阶段 — 有界收集后台/远程/钩子/系统事件；失败降级，不阻塞循环。
        await InjectPerceptionAsync(perception, context, cancellationToken).ConfigureAwait(false);
        loopState.Transit(QueryLoopOperation.PerceptionCompleted);
        context.HasEmittedStreamContent = false;
        return false;
    }

    private async Task<QueryIterationResult?> RunIterationWithRetryAsync(
        QueryMiddlewareContext context, CancellationToken cancellationToken,
        QueryLoopStateMachine loopState, CoreLoopAccumulator acc) {
        // 重试机制 — 已发出流式内容的部分输出不再整轮重试（否则重复文本上屏）
        while (acc.RetryCount <= _config.Retry.MaxRetries) {
            try {
                var result = await ExecuteIterationInternalAsync(context, cancellationToken).ConfigureAwait(false);
                acc.RetryCount = 0;
                return result;
            } catch (Exception ex) when (acc.RetryCount < _config.Retry.MaxRetries && IsRetryable(ex) && !context.HasEmittedStreamContent) {
                acc.RetryCount++;
                loopState.Transit(QueryLoopOperation.Retry);
                var delay = CalculateRetryDelay(acc.RetryCount);
                _logger?.LogWarning(ex, "[QueryEngine] 迭代执行失败，{RetryCount}/{MaxRetries} 次重试，等待 {DelayMs}ms",
                    acc.RetryCount, _config.Retry.MaxRetries, delay);
                NotifyRetry(context, ex.Message, acc.RetryCount, _config.Retry.MaxRetries, delay);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
        return null;
    }

    private static void ApplyIterationUsage(
        QueryMiddlewareContext context, QueryIterationResult iterationResult, CoreLoopAccumulator acc) {
        // 更新上下文的 Token 使用信息（最后一轮值）+ 跨轮累计（P7 权威校正数据源）
        context.InputTokens = iterationResult.InputTokens;
        context.OutputTokens = iterationResult.OutputTokens;
        acc.TotalInputTokens += iterationResult.InputTokens;
        acc.TotalOutputTokens += iterationResult.OutputTokens;
        if (iterationResult.Usage is { } iterUsage) acc.AddUsage(iterUsage);
        context.ToolName = iterationResult.ToolCall?.ToolName;
        context.HasToolCall = iterationResult.ToolCall is not null;
    }

    private enum NoToolOutcome { Continue, StopLoop, Completed }
    private enum ToolIterationOutcome { ContinueLoop, ReturnImmediately, BreakLoop }
    private enum ToolResultOutcome { Continue, StopBatch, Failed }

    private async Task<NoToolOutcome> ProcessNoToolCallsAsync(
        QueryMiddlewareContext context, CancellationToken cancellationToken, QueryLoopStateMachine loopState,
        PerceptionSession? perception, QueryIterationResult iterationResult, CoreLoopAccumulator acc,
        RoundGateSession roundGateSession, bool requireRoundGate, ILoopDetectionStrategy? loopDetection) {
        loopState.Transit(QueryLoopOperation.ResponseWithoutToolCalls);
        // 无工具调用本身就是主机观察到的直接行为；必须早于收尾前必达复查（FlushForEnd 会驱动状态机 finalize）。
        perception?.ObserveDirectResponse();
        if (TryApplyRoundGateStop(context, loopState, roundGateSession, requireRoundGate, ref acc.RoundGateRejections))
            return NoToolOutcome.Continue;
        // 收尾前最后一次必达复查 — 感知事件不得静默丢失（ADR 0217）
        var mustDeliverText = await CollectMustDeliverAsync(perception, cancellationToken).ConfigureAwait(false);
        if (ShouldBlockStopForMustDeliver(context, mustDeliverText, ref acc.PerceptionMustDeliverRounds, loopState))
            return NoToolOutcome.Continue;
        if (context.Options?.HasPendingIterationInput?.Invoke() == true) {
            context.IsQueryComplete = false;
            loopState.Transit(QueryLoopOperation.StopBlocked);
            return NoToolOutcome.Continue;
        }
        var textLoopHandling = HandleTextLoop(context, iterationResult.Content, loopDetection, ref acc.LoopWarningCount);
        if (textLoopHandling == LoopHandling.Stop) {
            loopState.Transit(QueryLoopOperation.Fail);
            return NoToolOutcome.StopLoop;
        }
        if (textLoopHandling == LoopHandling.Continue) {
            loopState.Transit(QueryLoopOperation.StopBlocked);
            return NoToolOutcome.Continue;
        }
        context.Stopwatch.Stop();
        context.IsQueryComplete = true;
        foreach (var hook in context.OnCompleteHooks) {
            await hook(context, cancellationToken).ConfigureAwait(false);
        }
        if (TryReplyStopHook(context, loopState, ref acc.StopHookReplies)) return NoToolOutcome.Continue;
        _logger?.LogInformation("[QueryEngine] 查询完成，耗时 {ElapsedMs}ms", context.Stopwatch.ElapsedMilliseconds);
        PublishCompletion(context, iterationResult, acc, loopState);
        return NoToolOutcome.Completed;
    }

    private bool TryApplyRoundGateStop(
        QueryMiddlewareContext context, QueryLoopStateMachine loopState, RoundGateSession roundGateSession,
        bool requireRoundGate, ref int roundGateRejections) {
        // TASK102/TASK132 轮次闸门：未通过状态机终验 → 回灌阻断消息并继续一轮
        switch (EvaluateRoundGateStop(requireRoundGate, roundGateSession, ref roundGateRejections,
            out var gateMaxRejections, out var gateVerdict)) {
            case RoundGateStopDecision.Blocked:
                context.ChatHistory.AddUserMessage(RoundGatePrompts.BuildStopBlockedMessage(
                    roundGateRejections, gateMaxRejections,
                    gateVerdict.Reason ?? "未通过闸门终验", roundGateSession.Recommend()));
                context.IsQueryComplete = false;
                loopState.Transit(QueryLoopOperation.StopBlocked);
                return true;
            case RoundGateStopDecision.Exhausted:
                context.PublishOutput(new QueryStreamChunk {
                    Type = AgentStreamChunkType.Content,
                    Content = $"⚠ 轮次闸门连续 {roundGateRejections} 次未通过（上限 {gateMaxRejections}），本轮已强制结束。"
                });
                return false;
            default:
                return false;
        }
    }

    private bool TryReplyStopHook(
        QueryMiddlewareContext context, QueryLoopStateMachine loopState, ref int stopHookReplies) {
        // TASK071 query2-③ — Stop hook 阻断消息以 user 消息回灌并继续一轮迭代，上限 5 轮防无限烧钱
        if (context.StopHookBlockingMessages.Count == 0 || stopHookReplies >= _config.MaxStopHookReplyRounds) return false;
        stopHookReplies++;
        foreach (var blockMessage in context.StopHookBlockingMessages) {
            _logger?.LogInformation("[QueryEngine] Stop hook 阻断回灌 ({Reply}/{Max}): {Message}",
                stopHookReplies, _config.MaxStopHookReplyRounds, blockMessage);
            context.ChatHistory.AddUserMessage(blockMessage);
        }
        context.StopHookBlockingMessages.Clear();
        context.IsQueryComplete = false;
        loopState.Transit(QueryLoopOperation.StopBlocked);
        return true;
    }

    private void PublishCompletion(
        QueryMiddlewareContext context, QueryIterationResult iterationResult,
        CoreLoopAccumulator acc, QueryLoopStateMachine loopState) {
        var content = SituationIntentProtocolFilter.Strip(iterationResult.Content);
        // P7：累计 usage 随 Complete chunk 透传 — metadata 未提供 token 数时保持 null（禁伪 0）
        loopState.Transit(QueryLoopOperation.Complete);
        context.PublishOutput(QueryChunkFactory.BuildCompletionChunk(content, context.ApiDurationMs, context.TotalToolCalls,
            acc.TotalTurns, context.TotalCostUsd, BuildCacheSafeParams(context), acc.BuildUsage(),
            QueryChunkFactory.MapFinishReasonToStopReason(iterationResult.FinishReason), iterationResult.ModelId,
            context.StructuredOutputFromTool));
    }

    private async Task<ToolIterationOutcome> ExecuteToolCallsForIterationAsync(
        QueryMiddlewareContext context, CancellationToken cancellationToken, QueryLoopStateMachine loopState,
        QueryIterationResult iterationResult, CoreLoopAccumulator acc,
        ILoopDetectionStrategy? loopDetection, RoundGateSession roundGateSession, PerceptionSession? perception) {
        loopState.Transit(QueryLoopOperation.ResponseWithToolCalls);
        // 依次执行本轮所有工具调用 — 并发安全工具合批并行，非并发安全工具独占批次（ADR 0160）
        var scheduledToolCalls = ScheduleToolCalls(iterationResult.ToolCalls, _config.MaxToolCallIterations - context.TotalToolCalls);
        var concurrencyClassifier = _serviceProvider?.GetService<IToolConcurrencyClassifier>();
        var batchStart = 0;
        var stopProcessing = false;
        while (batchStart < scheduledToolCalls.Count && !stopProcessing) {
            var batchEnd = await DetermineBatchEndAsync(scheduledToolCalls, batchStart, concurrencyClassifier, cancellationToken).ConfigureAwait(false);
            if (batchEnd - batchStart > 1) {
                Diag.WriteLine($"[TOOL-PARALLEL] batch={batchEnd - batchStart} tools={string.Join(',', scheduledToolCalls.Skip(batchStart).Take(batchEnd - batchStart).Select(x => x.Call.ToolName))}");
            }
            var firstCallNumber = context.TotalToolCalls + 1;
            PublishToolCallStarts(context, scheduledToolCalls, batchStart, batchEnd, firstCallNumber);
            for (var i = batchStart; i < batchEnd; i++)
                perception?.ObserveToolCallStarted(scheduledToolCalls[i].Call.ToolName);
            context.TotalToolCalls = firstCallNumber + (batchEnd - batchStart) - 1;
            // 批次内先全部启动，再按原调用顺序逐条 await — 并行收益 + 历史/事件顺序与串行一致
            var batchTasks = new Task<ToolResult?>[batchEnd - batchStart];
            for (var i = 0; i < batchTasks.Length; i++) {
                batchTasks[i] = TryExecuteToolAsync(scheduledToolCalls[batchStart + i].Call, context.Options, cancellationToken);
            }
            for (var i = 0; i < batchTasks.Length; i++) {
                var scheduled = scheduledToolCalls[batchStart + i];
                var toolResult = await batchTasks[i].ConfigureAwait(false);
                if (toolResult is null) {
                    // 取消时未完成的工具调用补写 (aborted) — assistant 工具调用消息后必须有对应结果
                    WriteAbortedToolResults(context, iterationResult.ToolCalls, scheduled.OriginalIndex, iterationResult.Content);
                    throw new OperationCanceledException(cancellationToken);
                }
                perception?.ObserveToolCallCompleted(scheduled.Call.ToolName, !toolResult.IsError);
                var outcome = await ProcessToolResultAsync(context, cancellationToken, loopState, scheduled.Call,
                    toolResult, firstCallNumber + i, iterationResult.Content, acc, roundGateSession).ConfigureAwait(false);
                if (outcome == ToolResultOutcome.Failed) return ToolIterationOutcome.ReturnImmediately;
                if (outcome == ToolResultOutcome.StopBatch) {
                    stopProcessing = true;
                    break;
                }
            }
            // 工具调用序列循环检测 — 本批工具结果已写入历史，注入警告后进入下一轮。
            if (HandleToolCallLoop(context, scheduledToolCalls.GetRange(batchStart, batchEnd - batchStart), loopDetection,
                ref acc.LoopWarningCount, ref acc.LastToolSignature, ref acc.RepeatedToolCount)) {
                loopState.Transit(QueryLoopOperation.Fail);
                return ToolIterationOutcome.ReturnImmediately;
            }
            batchStart = batchEnd;
        }
        loopState.Transit(QueryLoopOperation.ToolsCompleted);
        if (context.ShouldBreak) {
            loopState.Transit(QueryLoopOperation.Fail);
            return ToolIterationOutcome.BreakLoop;
        }
        loopState.Transit(QueryLoopOperation.ObservationCompleted);
        return ToolIterationOutcome.ContinueLoop;
    }

    private static void PublishToolCallStarts(
        QueryMiddlewareContext context, List<ScheduledToolCall> scheduledToolCalls,
        int batchStart, int batchEnd, int firstCallNumber) {
        for (var i = batchStart; i < batchEnd; i++) {
            var toolCall = scheduledToolCalls[i].Call;
            var callNumber = firstCallNumber + (i - batchStart);
            context.ToolName = toolCall.ToolName;
            context.HasToolCall = true;
            context.PublishOutput(new QueryStreamChunk {
                Type = AgentStreamChunkType.ToolCallStart,
                ToolName = toolCall.ToolName,
                ToolCallId = toolCall.ToolCallId,
                ToolArguments = toolCall.RawArguments,
                ToolCallNumber = callNumber
            });
        }
    }

    private async Task<ToolResultOutcome> ProcessToolResultAsync(
        QueryMiddlewareContext context, CancellationToken cancellationToken, QueryLoopStateMachine loopState,
        ToolCallRequest toolCall, ToolResult toolResult, int callNumber, string? assistantContent,
        CoreLoopAccumulator acc, RoundGateSession roundGateSession) {
        // TASK102/TASK132 轮次闸门：记录选择 → 更新状态机 → 把推荐与熔断提示并入工具结果
        if (!toolResult.IsError && RoundGatePolicy.TryReadInvocation(toolCall.ToolName, toolCall.Arguments, toolCall.RawArguments, out var gateInvocation)) {
            var gateStep = roundGateSession.Record(gateInvocation);
            toolResult = AppendRoundGateAdvisory(toolResult, gateStep);
            _logger?.LogInformation("[RoundGate] choice={Choice} recommended={Recommended} appeal={IsAppeal} fuse={Fuse}",
                gateStep.Choice.ToValue(), gateStep.Recommendation.Choice.ToValue(),
                gateStep.IsAppeal, gateStep.Fuse?.ForcedChoice.ToValue() ?? "-");
        }
        context.PublishOutput(QueryChunkFactory.BuildToolCallEndChunk(toolCall.ToolName, toolCall.ToolCallId, toolResult, callNumber));
        await AddToolResultToHistory(context, toolCall, toolResult, assistantContent).ConfigureAwait(false);
        // TASK071-C6 — 结构化输出捕获 + 合成工具调用计数 + 重试上限
        if (toolResult.StructuredOutput is { } structuredOutput) context.StructuredOutputFromTool = structuredOutput;
        if (toolCall.ToolName == SystemToolNameEnumConstants.SyntheticOutput) {
            context.StructuredOutputCallCount++;
            if (context.StructuredOutputCallCount >= context.MaxStructuredOutputRetries) {
                _logger?.LogWarning("[QueryEngine] StructuredOutput 合成工具调用次数超限: {Count}/{Max}",
                    context.StructuredOutputCallCount, context.MaxStructuredOutputRetries);
                loopState.Transit(QueryLoopOperation.Fail);
                context.PublishOutput(QueryChunkFactory.BuildStructuredOutputRetryExhaustedErrorChunk(context.MaxStructuredOutputRetries));
                return ToolResultOutcome.Failed;
            }
        }
        // 子代理 usage 累计 — agent 工具的 ToolResult.Usage 携带子代理 token 用量（含缓存命中）
        if (toolResult.Usage is { } subagentUsage) acc.AddUsage(subagentUsage);
        foreach (var hook in context.AfterToolCallHooks) {
            await hook(context, cancellationToken).ConfigureAwait(false);
        }
        return context.ShouldBreak ? ToolResultOutcome.StopBatch : ToolResultOutcome.Continue;
    }

    /// <summary>
    /// 创建本次查询的感知会话 — 未启用/未装配感知源时返回 null（保持旧行为）。
    /// </summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>感知会话或 null。</returns>
    private async Task<PerceptionSession?> CreatePerceptionSessionAsync(QueryMiddlewareContext context, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.PerceptionEnabled) {
            Diag.WriteLine("[PERCEPTION] disabled by JCC_PERCEPTION");
            return null;
        }

        if (_serviceProvider is null) {
            Diag.WriteLine("[PERCEPTION] skipped: no service provider");
            return null;
        }

        var sources = _serviceProvider.GetService<IEnumerable<IPerceptionSource>>();
        var sourceList = sources?.ToList() ?? [];
        await AddEnvironmentPerceptionSourceAsync(sourceList, context, cancellationToken).ConfigureAwait(false);
        await AddSituationPerceptionSourceAsync(sourceList, context, cancellationToken).ConfigureAwait(false);
        if (sources is null)
            Diag.WriteLine("[PERCEPTION] IPerceptionSource enumeration unavailable; environment-only mode");
        // 长任务漂移自检：每小时泵一次，要求诚实汇报、检查主任务偏差、写记忆并回溯历史。
        if (JccFeatureFlags.LongTaskPumpEnabled) {
            var startedAt = Stopwatch.GetTimestamp();
            sourceList.Add(new LongTaskPumpSource(
                () => Stopwatch.GetElapsedTime(startedAt),
                FeatureFlagCatalog.GetTimeSpan("PerceptionSession.LongTaskPumpIntervalMs")));
        }
        AddToolTaskWatchdogSource(sourceList);
        if (sourceList.Count == 0) {
            Diag.WriteLine("[PERCEPTION] skipped: no sources registered");
            return null;
        }

        var hasBackgroundDigest = context.ChatHistory.Any(message =>
            message.Role == MessageRole.User
            && (message.Content?.StartsWith(IBackgroundStatusDigest.MessageOpenTag, StringComparison.Ordinal) == true
                || message.Content?.StartsWith(PerceptionSession.MessageOpenTag, StringComparison.Ordinal) == true));
        Diag.WriteLine($"[PERCEPTION] session sources={sourceList.Count} backgroundAlreadyInjected={hasBackgroundDigest}");
        // 闹钟标记探针：压缩摘要的“其他”字段保留 jcc-alarm:<id> 时，事件不再重复泵送。
        bool MarkerPresent(string marker) => context.ChatHistory.Any(message =>
            message.Content?.Contains(marker, StringComparison.Ordinal) == true);
        return new PerceptionSession(sourceList, hasBackgroundDigest, MarkerPresent);
    }

    /// <summary>装配系统环境感知源：第 0 轮环境预检/Git 冲突捕获 + 每次 ReAct 步首快照观测 + YAML 触发原语状态机投递（DSG073/DSG074）。</summary>
    private async Task AddEnvironmentPerceptionSourceAsync(
        List<IPerceptionSource> sourceList, QueryMiddlewareContext context, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.EnvironmentInboxEnabled) return;
        var rules = RuntimeEventRules.Default;
        var cwd = SubAgentContext.GetEffectiveCwd();
        var overlapRule = rules.Resolve("git_worktree_overlap");
        var envRule = rules.Resolve("environment_round_zero");
        var runOverlap = overlapRule.Bootstrap && overlapRule.Hint && rules.IsEnabled(overlapRule);
        var runEnvProbe = envRule.Bootstrap && envRule.Hint && rules.IsEnabled(envRule)
            && (rules.RoundZero.Tools.Count > 0 || rules.RoundZero.InstructionFiles.Count > 0);
        var roundZero = new EnvironmentRoundZeroResult();
        if (runOverlap || runEnvProbe) {
            // 0 轮环境捕获必须在感知源 300ms 超时预算之外完成（工具探测 + Git 冲突扫描可能耗时更久）；
            // 捕获结果注入源后在首次 Collect 内驱动 round_zero 状态机与投递状态机
            var factsTask = runEnvProbe
                ? EnvironmentRoundZeroProbe.Default.ProbeAsync(cwd, rules.RoundZero, cancellationToken)
                : Task.FromResult<IReadOnlyList<EnvironmentFact>>([]);
            var conflictsTask = runOverlap
                ? EnvironmentBootstrapProbe.ProbeAsync(cwd, cancellationToken)
                : Task.FromResult<IReadOnlyList<EnvironmentConflict>>([]);
            await Task.WhenAll(factsTask, conflictsTask).ConfigureAwait(false);
            var facts = await factsTask.ConfigureAwait(false);
            if (runEnvProbe && rules.RoundZero.InstallMode == RuntimeRoundZeroConfig.InstallModeBackground && facts.Count > 0)
                facts = StartRoundZeroBackgroundInstalls(facts, cwd, rules.RoundZero, context);
            roundZero = new EnvironmentRoundZeroResult {
                Facts = facts,
                Conflicts = await conflictsTask.ConfigureAwait(false),
            };
        }
        // 每次 ReAct 迭代步首 Observe 轻量快照，让 ReAct 期间的 commit/分支变化驱动 every_commit 原语
        sourceList.Add(new EnvironmentPerceptionSource(
            EnvironmentEventLog.Default, rules,
            workingDirectory: cwd,
            roundZeroResult: roundZero));
        Diag.WriteLine($"[PERCEPTION-ENV] wired round0_env_probe={runEnvProbe} round0_overlap_probe={runOverlap} observe_per_step=true install_mode={rules.RoundZero.InstallMode} rules=enabled facts={roundZero.Facts.Count} conflicts={roundZero.Conflicts.Count}");
    }

    /// <summary>
    /// 装配显式流程感知源（DSG075 / ADR 0237）— 读取会话上一环境锚点，探测当前电脑/工具链/项目/Git，
    /// 驱动五个状态机并在换电脑/换目录时通过 MustDeliver 告知 AI；锚点变化时回写 meta.json。
    /// </summary>
    private async Task AddSituationPerceptionSourceAsync(
        List<IPerceptionSource> sourceList, QueryMiddlewareContext context, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.SituationPerceptionEnabled) return;
        var cwd = SubAgentContext.GetEffectiveCwd();
        var sessionId = ResolveSituationSessionId(context);
        var transcripts = _serviceProvider?.GetService<ITranscriptService>();
        var (existingInfo, previous) = await LoadSituationContextAsync(transcripts, sessionId, cancellationToken).ConfigureAwait(false);
        var session = await CollectSituationAsync(cwd, previous, cancellationToken).ConfigureAwait(false);
        await PersistSituationAnchorAsync(transcripts, sessionId, cwd, existingInfo, session, cancellationToken).ConfigureAwait(false);
        sourceList.Add(new SituationPerceptionSource(session));
        Diag.WriteLine($"[PERCEPTION-SITUATION] wired intent={session.Intent.State} env={session.EnvironmentState} os={session.OsState} project={session.ProjectState} git={session.GitState} changed={string.Join(',', session.Switch.ChangedAspects)}");
    }

    /// <summary>解析当前查询所属会话 ID — QueryOptions 未透传时回退宿主的当前会话（CLI/TUI/GUI 均应落同一 meta.json）。</summary>
    private string? ResolveSituationSessionId(QueryMiddlewareContext context) {
        if (!string.IsNullOrWhiteSpace(context.Options?.SessionId)) return context.Options.SessionId;
        return _serviceProvider?.GetService<IChatContextManager>()?.SessionId;
    }

    private static async Task<(SessionInfo? Info, SituationAnchor? Previous)> LoadSituationContextAsync(
        ITranscriptService? transcripts, string? sessionId, CancellationToken cancellationToken) {
        if (transcripts is null || string.IsNullOrWhiteSpace(sessionId)) return (null, null);
        SessionInfo? info = null;
        try {
            info = await transcripts.GetSessionInfoAsync(sessionId, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[PERCEPTION-SITUATION] read session meta failed: {ex.GetType().Name}: {ex.Message}");
        }
        if (info is null) return (null, null);
        var anchor = new SituationAnchor {
            Host = info.EnvironmentHost,
            WorkingDirectory = info.EnvironmentWorkingDirectory,
            Signature = info.EnvironmentSignature,
        };
        return (info, anchor.IsEmpty ? null : anchor);
    }

    private static async Task<SituationSession> CollectSituationAsync(
        string cwd, SituationAnchor? previous, CancellationToken cancellationToken) {
        try {
            return await SituationSession.CollectAsync(cwd, previous, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-SITUATION] collect exception: {ex.GetType().Name}: {ex.Message}");
            var host = SituationHost.Capture(cwd);
            var failedAnchor = new SituationAnchor { Host = host.HostKey, WorkingDirectory = host.WorkingDirectory };
            return SituationSession.FromProbeResult(new SituationProbeResult {
                Snapshot = new SituationSnapshot { Host = host, DegradedReasons = [$"collect:{ex.GetType().Name}: {ex.Message}"] },
                Switch = new SituationSwitch { Current = failedAnchor },
                Anchor = failedAnchor,
                CollectionError = $"{ex.GetType().Name}: {ex.Message}",
            });
        }
    }

    private static async Task PersistSituationAnchorAsync(
        ITranscriptService? transcripts, string? sessionId, string cwd, SessionInfo? existingInfo,
        SituationSession session, CancellationToken cancellationToken) {
        if (transcripts is null || string.IsNullOrWhiteSpace(sessionId) || session.Unavailable) return;
        var anchor = session.Anchor;
        var anchorChanged = existingInfo is null
            || !string.Equals(existingInfo.EnvironmentHost, anchor.Host, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(existingInfo.EnvironmentWorkingDirectory, anchor.WorkingDirectory, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(existingInfo.EnvironmentSignature, anchor.Signature, StringComparison.OrdinalIgnoreCase);
        if (!anchorChanged) return;
        try {
            var info = existingInfo ?? new SessionInfo {
                Id = sessionId,
                ProjectPath = cwd,
                ProjectName = Path.GetFileName(cwd),
                CreatedAt = DateTime.UtcNow,
            };
            await transcripts.SaveSessionInfoAsync(sessionId, info with {
                EnvironmentHost = anchor.Host,
                EnvironmentWorkingDirectory = anchor.WorkingDirectory,
                EnvironmentSignature = anchor.Signature,
            }, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[PERCEPTION-SITUATION] save anchor failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>装配看门狗投影源：优先复用宿主级常驻监控（ADR 0227），未注册时回退本地实例（独立宿主/测试）。</summary>
    private void AddToolTaskWatchdogSource(List<IPerceptionSource> sourceList) {
        if (!JccFeatureFlags.ToolWatchdogEnabled || _serviceProvider is null)
            return;
        var suspectAfter = FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WatchdogSuspectMs");
        var escalateAfter = FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WatchdogEscalateMs");
        var taskHost = _serviceProvider.GetService<IToolTaskHost>();
        var lockProbe = _serviceProvider.GetService<ILockWaitProbe>();
        var networkProbe = _serviceProvider.GetService<INetworkReconnectProbe>();
        var monitor = _serviceProvider.GetService<ToolTaskWatchdogMonitor>();
        var recovery = BuildWatchdogRecovery(taskHost);
        if (monitor is not null) {
            sourceList.Add(new ToolTaskWatchdogSource(monitor));
        } else {
            sourceList.Add(new ToolTaskWatchdogSource(
                taskHost, suspectAfter, escalateAfter,
                systemActuator: _serviceProvider.GetService<ISystemActuatorRegistry>(),
                mailbox: _serviceProvider.GetService<IAgentNotificationQueue>(),
                lockProbe: lockProbe,
                networkProbe: networkProbe,
                recovery: recovery));
        }
        var recoveryWired = recovery is not null
            || (monitor is not null && taskHost is not null && JccFeatureFlags.ToolWatchdogAutoRecoveryEnabled);
        Diag.WriteLine($"[PERCEPTION] tool-task-watchdog wired suspect={suspectAfter.TotalSeconds:F0}s escalate={escalateAfter.TotalSeconds:F0}s " +
            $"lockProbe={lockProbe is not null} networkProbe={networkProbe is not null} recovery={recoveryWired} " +
            $"mode={(monitor is not null ? "resident" : "local")}");
    }

    /// <summary>
    /// 看门狗自动恢复装配 — 关闭开关或缺少任务宿主时返回 null（只给建议）；
    /// 开启时只读类升级态可由恢复执行器取消并重启一次，并重新登记完成回灌（ADR 0225）。
    /// </summary>
    /// <param name="host">工具任务宿主。</param>
    private ToolTaskRecoveryExecutor? BuildWatchdogRecovery(IToolTaskHost? host) {
        if (host is null || !JccFeatureFlags.ToolWatchdogAutoRecoveryEnabled)
            return null;

        var maxAttempts = FeatureFlagCatalog.GetInt("PerceptionSession.WatchdogRecoveryMaxAttempts");
        return new ToolTaskRecoveryExecutor(host, maxAttempts,
            (restarted, toolName, sessionId) => ScheduleCompletionWake(restarted, host, toolName, sessionId));
    }

    /// <summary>
    /// 感知阶段注入 — 收集失败/超时只降级，不影响主循环。
    /// </summary>
    /// <param name="perception">感知会话（null=关闭）。</param>
    /// <param name="context">查询上下文。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static async Task InjectPerceptionAsync(
        PerceptionSession? perception, QueryMiddlewareContext context, CancellationToken cancellationToken) {
        if (perception is null) {
            return;
        }

        try {
            var snapshot = await perception.CollectAsync(cancellationToken).ConfigureAwait(false);
            var text = perception.Consume(snapshot);
            if (text.Length == 0) {
                return;
            }

            context.ChatHistory.AddUserMessage(text);
            Diag.WriteLine($"[PERCEPTION] inject len={text.Length} handles={snapshot.Handles.Count} events={snapshot.Events.Count}");
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION] 注入失败已跳过: {ex.Message}");
        }
    }

    /// <summary>
    /// 收尾前必达裁决 — 有待送达事件时回灌并阻止收尾，超过上限则发出警告后放行。
    /// </summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="mustDeliverText">必达注入文本。</param>
    /// <param name="rounds">已回灌轮数。</param>
    /// <param name="loopState">循环状态机。</param>
    /// <returns>需要阻止收尾返回 true。</returns>
    private static bool ShouldBlockStopForMustDeliver(
        QueryMiddlewareContext context, string mustDeliverText, ref int rounds, QueryLoopStateMachine loopState) {
        if (string.IsNullOrEmpty(mustDeliverText)) {
            return false;
        }

        if (rounds >= MaxPerceptionMustDeliverRounds) {
            context.PublishOutput(new QueryStreamChunk {
                Type = AgentStreamChunkType.Content,
                Content = $"⚠ 感知事件连续 {rounds} 轮未消费，本轮已强制结束（详见诊断日志）。"
            });
            return false;
        }

        rounds++;
        context.ChatHistory.AddUserMessage(mustDeliverText);
        Diag.WriteLine($"[PERCEPTION] 收尾前必达回灌 round={rounds}");
        loopState.Transit(QueryLoopOperation.StopBlocked);
        return true;
    }

    /// <summary>
    /// 收尾前必达复查 — 只取必达事件，返回空串表示没有待送达事实。
    /// </summary>
    /// <param name="perception">感知会话（null=关闭）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>必达注入文本；无内容为空串。</returns>
    private static async Task<string> CollectMustDeliverAsync(
        PerceptionSession? perception, CancellationToken cancellationToken) {
        if (perception is null) {
            return string.Empty;
        }

        try {
            perception.FlushForEnd();
            var snapshot = await perception.CollectAsync(cancellationToken).ConfigureAwait(false);
            return perception.Consume(snapshot, mustDeliverOnly: true);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION] 必达复查失败已跳过: {ex.Message}");
            return string.Empty;
        }
    }

    // IQueryEngine 接口实现
    /// <summary>
    /// 执行查询并返回完整字符串结果（阻塞枚举）
    /// </summary>
    /// <param name="query">用户查询</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完整响应字符串</returns>
    public Task<string> ExecuteQueryAsync(string query, CancellationToken cancellationToken = default) {
        var chatHistory = new MessageList();
        var result = new StringBuilder();

        foreach (var chunk in QueryAsync(query, chatHistory, cancellationToken).ToBlockingEnumerable(cancellationToken)) {
            if (chunk.Content != null) {
                result.Append(chunk.Content);
            }
        }

        return Task.FromResult(result.ToString());
    }

    /// <summary>
    /// 获取聊天补全服务
    /// </summary>
    /// <returns>查询服务接口</returns>
    public IQueryService GetChatCompletionService() {
        return _kernel.GetChatCompletionService();
    }

    /// <summary>
    /// 获取 LLM 客户端
    /// </summary>
    /// <returns>聊天客户端</returns>
    public IChatClient GetKernel() {
        return _kernel;
    }

    private JoinCode.Abstractions.LLM.Chat.CacheSafeParams? BuildCacheSafeParams(QueryMiddlewareContext context) {
        var existing = context.Options?.CacheSafeParams;

        return new JoinCode.Abstractions.LLM.Chat.CacheSafeParams {
            RenderedSystemPrompt = existing?.RenderedSystemPrompt,
            ModelId = existing?.ModelId,
            ToolNames = existing?.ToolNames ?? [],
            UserContext = existing is not null
                ? new Dictionary<string, string>(existing.UserContext)
                : [],
            SystemContext = existing is not null
                ? new Dictionary<string, string>(existing.SystemContext)
                : [],
            ContentReplacementState = context.Options?.ContentReplacementState?.Clone()
        };
    }

    /// <summary>
    /// 核心执行中间件 — 管道最内层，执行 LLM 调用 + 工具执行循环
    /// </summary>
    internal sealed class QueryCoreMiddleware : IMiddleware<QueryMiddlewareContext> {
        /// <summary>无状态终点，查询与 profile 重建共用此实例。</summary>
        internal static QueryCoreMiddleware Instance { get; } = new();

        /// <summary>核心委托由每轮查询上下文提供，终点不持有引擎实例。</summary>
        private QueryCoreMiddleware() { }

        /// <summary>
        /// 执行核心循环 — 不调用 next()，作为管道终端
        /// </summary>
        /// <param name="context">中间件上下文</param>
        /// <param name="next">下一委托（不调用）</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>表示异步操作的任务</returns>
        public Task InvokeAsync(QueryMiddlewareContext context, MiddlewareDelegate<QueryMiddlewareContext> next, CancellationToken ct) {
            var executeCore = context.ExecuteCoreAsync
                ?? throw new InvalidOperationException("查询管道终点缺少核心执行委托；请从 QueryEngine.QueryAsync 启动查询。");
            return executeCore(context, ct);
        }
    }
}







