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
    public QueryEngine(
        IChatClient kernel,
        IToolRegistry toolRegistry,
        IOptions<QueryEngineConfig> configOptions,
        IServiceProvider? serviceProvider = null,
        ILogger<QueryEngine>? logger = null,
        ILoggerFactory? loggerFactory = null,
        IToolExecutionGateway? toolExecutionGateway = null) {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        _toolRegistry = toolRegistry ?? throw new ArgumentNullException(nameof(toolRegistry));
        _toolExecutionGateway = toolExecutionGateway;
        _config = configOptions?.Value ?? new QueryEngineConfig();
        _serviceProvider = serviceProvider;
        _logger = logger;
        _loggerFactory = loggerFactory;
        _pipeline = new Lazy<MiddlewarePipeline<QueryMiddlewareContext>>(BuildPipeline, LazyThreadSafetyMode.ExecutionAndPublication);
        // 执行位注册表以内嵌资源为唯一事实源：解析一次、全局复用（组级默认 + 工具级覆盖 + 工具→组索引）。
        _executionPolicy = new Lazy<ToolExecutionPolicy>(
            () => NodeManifestLoader.LoadExecutionPolicyWithToolIndexFromResources(),
            LazyThreadSafetyMode.ExecutionAndPublication);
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
        var perception = CreatePerceptionSession(context);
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
        var retryCount = 0;
        var totalInputTokens = 0;
        var totalOutputTokens = 0;
        var totalCacheRead = 0;
        var totalCacheCreation = 0;
        var totalReasoning = 0;
        var stopHookReplies = 0;
        var perceptionMustDeliverRounds = 0;
        var totalTurns = 0;
        // TASK102/TASK132 轮次闸门：状态机单源（计数器 + 推荐 + 熔断 + 完成终验）与已拦截收尾次数
        var roundGateSession = new RoundGateSession(RoundGatePolicy.ReadStrictMode());
        var roundGateRejections = 0;
        var requireRoundGate = context.Options is { RequireRoundGate: true }
            && context.Options.IsToolAllowed(RoundGatePolicy.ToolName);

        // TASK103 循环检测归一 — 唯一循环实现内建检测，ChatService/mainAgent 路径同时生效
        var loopDetection = context.Options?.LoopDetectionStrategy;
        var loopWarningCount = 0;
        var lastToolSignature = string.Empty;
        var repeatedToolCount = 0;

        while (context.TotalToolCalls < _config.MaxToolCallIterations) {
            cancellationToken.ThrowIfCancellationRequested();
            totalTurns++;


            // 迭代开始回调（TASK103 — ChatService 查询后端步首注入 steer 输入）
            if (context.Options?.OnIterationStart is { } onIterationStart) {
                await onIterationStart(context.ChatHistory, cancellationToken).ConfigureAwait(false);
            }

            // 迭代前钩子（USD 预算检查等）
            foreach (var hook in context.BeforeIterationHooks) {
                await hook(context, cancellationToken).ConfigureAwait(false);
            }

            if (context.ShouldStop) {
                loopState.Transit(QueryLoopOperation.Fail);
                break;
            }

            // 感知阶段 — 有界收集后台/远程/钩子/系统事件；失败降级，不阻塞循环。
            await InjectPerceptionAsync(perception, context, cancellationToken).ConfigureAwait(false);
            loopState.Transit(QueryLoopOperation.PerceptionCompleted);
            QueryIterationResult? iterationResult = null;
            var success = false;
            context.HasEmittedStreamContent = false;

            // 重试机制 — 已发出流式内容的部分输出不再整轮重试（否则重复文本上屏）
            while (!success && retryCount <= _config.Retry.MaxRetries) {
                try {
                    iterationResult = await ExecuteIterationInternalAsync(
                        context, cancellationToken).ConfigureAwait(false);
                    success = true;
                    retryCount = 0;
                } catch (Exception ex) when (retryCount < _config.Retry.MaxRetries && IsRetryable(ex) && !context.HasEmittedStreamContent) {
                    retryCount++;
                    loopState.Transit(QueryLoopOperation.Retry);
                    var delay = CalculateRetryDelay(retryCount);
                    _logger?.LogWarning(ex, "[QueryEngine] 迭代执行失败，{RetryCount}/{MaxRetries} 次重试，等待 {DelayMs}ms",
                        retryCount, _config.Retry.MaxRetries, delay);
                    NotifyRetry(context, ex.Message, retryCount, _config.Retry.MaxRetries, delay);
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }

            if (!success || iterationResult == null) {
                loopState.Transit(QueryLoopOperation.Fail);
                context.PublishOutput(QueryChunkFactory.BuildRetryExhaustedErrorChunk(_config.Retry.MaxRetries));
                return;
            }

            // 更新上下文的 Token 使用信息（最后一轮值 — 钩子消费语义不变）+ 跨轮累计（P7 权威校正数据源）
            context.InputTokens = iterationResult.InputTokens;
            context.OutputTokens = iterationResult.OutputTokens;
            totalInputTokens += iterationResult.InputTokens;
            totalOutputTokens += iterationResult.OutputTokens;
            if (iterationResult.Usage is { } iterUsage) {
                totalCacheRead += iterUsage.CacheReadInputTokens;
                totalCacheCreation += iterUsage.CacheCreationInputTokens;
                totalReasoning += iterUsage.ReasoningTokens;
            }
            context.ToolName = iterationResult.ToolCall?.ToolName;
            context.HasToolCall = iterationResult.ToolCall is not null;

            // LLM 调用后钩子（Token 预算消耗、成本追踪等）
            foreach (var hook in context.AfterLlmCallHooks) {
                await hook(context, cancellationToken).ConfigureAwait(false);
            }

            // 异常输出已注入纠正提示词 — 不进入收尾判定，直接下一轮重试
            if (iterationResult.RequestsAnotherTurn) {
                loopState.Transit(QueryLoopOperation.NextIteration);
                continue;
            }

            // 处理查询完成（无工具调用）
            if (iterationResult.ToolCalls.Count == 0) {
                loopState.Transit(QueryLoopOperation.ResponseWithoutToolCalls);
                // TASK102/TASK132 轮次闸门：未通过状态机终验 → 回灌阻断消息并继续一轮（独立于 Stop hook 计数）
                switch (EvaluateRoundGateStop(requireRoundGate, roundGateSession, ref roundGateRejections, out var gateMaxRejections, out var gateVerdict)) {
                    case RoundGateStopDecision.Blocked:
                        context.ChatHistory.AddUserMessage(
                            RoundGatePrompts.BuildStopBlockedMessage(
                                roundGateRejections, gateMaxRejections,
                                gateVerdict.Reason ?? "未通过闸门终验", roundGateSession.Recommend()));
                        context.IsQueryComplete = false;
                        loopState.Transit(QueryLoopOperation.StopBlocked);
                        continue;

                    case RoundGateStopDecision.Exhausted:
                        context.PublishOutput(new QueryStreamChunk {
                            Type = AgentStreamChunkType.Content,
                            Content = $"⚠ 轮次闸门连续 {roundGateRejections} 次未通过（上限 {gateMaxRejections}），本轮已强制结束。"
                        });
                        break;
                }

                // 收尾前最后一次必达复查 — 感知事件（钩子失败/睡眠恢复/失联）不得静默丢失（ADR 0217）
                var mustDeliverText = await CollectMustDeliverAsync(perception, cancellationToken).ConfigureAwait(false);
                if (ShouldBlockStopForMustDeliver(context, mustDeliverText, ref perceptionMustDeliverRounds, loopState)) {
                    continue;
                }

                // 轮内注入未消费完时不得收尾（TASK103 — 对齐 chat 循环 HasPendingSteerInput）
                if (context.Options?.HasPendingIterationInput?.Invoke() == true) {
                    context.IsQueryComplete = false;
                    loopState.Transit(QueryLoopOperation.StopBlocked);
                    continue;
                }

                // 纯文本循环检测 — 命中则警告并继续一轮；连续命中达上限强制结束，避免 mainAgent 路径无干预。
                var textLoopHandling = HandleTextLoop(context, iterationResult.Content, loopDetection, ref loopWarningCount);
                if (textLoopHandling == LoopHandling.Stop) {
                    loopState.Transit(QueryLoopOperation.Fail);
                    return;
                }
                if (textLoopHandling == LoopHandling.Continue) {
                    loopState.Transit(QueryLoopOperation.StopBlocked);
                    continue;
                }

                context.Stopwatch.Stop();
                context.IsQueryComplete = true;

                // 查询完成钩子（空闲提醒、停止 Hook 等）
                foreach (var hook in context.OnCompleteHooks) {
                    await hook(context, cancellationToken).ConfigureAwait(false);
                }

                // TASK071 query2-③ — 对齐 TS stopHooks.ts:257-263 + 296-309：Stop hook 阻断消息
                // 以 user 消息回灌并继续一轮迭代（模型收到阻断说明后继续收尾），上限 5 轮防无限烧钱
                if (context.StopHookBlockingMessages.Count > 0 && stopHookReplies < _config.MaxStopHookReplyRounds) {
                    stopHookReplies++;
                    foreach (var blockMessage in context.StopHookBlockingMessages) {
                        _logger?.LogInformation("[QueryEngine] Stop hook 阻断回灌 ({Reply}/{Max}): {Message}",
                            stopHookReplies, _config.MaxStopHookReplyRounds, blockMessage);
                        context.ChatHistory.AddUserMessage(blockMessage);
                    }

                    context.StopHookBlockingMessages.Clear();
                    context.IsQueryComplete = false;
                    loopState.Transit(QueryLoopOperation.StopBlocked);
                    continue;
                }

                _logger?.LogInformation("[QueryEngine] 查询完成，耗时 {ElapsedMs}ms", context.Stopwatch.ElapsedMilliseconds);

                var content = iterationResult.Content ?? string.Empty;
                // P7：累计 usage 随 Complete chunk 透传 — metadata 未提供 token 数时保持 null（禁伪 0）
                var usage = (totalInputTokens > 0 || totalOutputTokens > 0)
                    ? new JoinCode.Abstractions.LLM.Chat.TokenUsage {
                        PromptTokens = totalInputTokens,
                        CompletionTokens = totalOutputTokens,
                        CacheReadInputTokens = totalCacheRead,
                        CacheCreationInputTokens = totalCacheCreation,
                        ReasoningTokens = totalReasoning,
                    }
                    : null;
                // duration_api_ms 取 API 调用累计耗时（TASK103 #46）；墙上时间在日志里单独可见。
                loopState.Transit(QueryLoopOperation.Complete);
                context.PublishOutput(QueryChunkFactory.BuildCompletionChunk(content, context.ApiDurationMs, context.TotalToolCalls, totalTurns, context.TotalCostUsd, BuildCacheSafeParams(context), usage, QueryChunkFactory.MapFinishReasonToStopReason(iterationResult.FinishReason), iterationResult.ModelId, context.StructuredOutputFromTool));
                return;
            }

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

                context.TotalToolCalls = firstCallNumber + (batchEnd - batchStart) - 1;

                // 批次内先全部启动，再按原调用顺序逐条 await — 并行收益 + 历史/事件顺序与串行一致
                var batchTasks = new Task<ToolResult?>[batchEnd - batchStart];
                for (var i = 0; i < batchTasks.Length; i++) {
                    batchTasks[i] = TryExecuteToolAsync(scheduledToolCalls[batchStart + i].Call, context.Options, cancellationToken);
                }

                for (var i = 0; i < batchTasks.Length; i++) {
                    var scheduled = scheduledToolCalls[batchStart + i];
                    var toolCall = scheduled.Call;
                    var callNumber = firstCallNumber + i;
                    var toolResult = await batchTasks[i].ConfigureAwait(false);
                    if (toolResult is null) {
                        // 取消时未完成的工具调用补写 (aborted) — assistant 工具调用消息后必须有对应结果，历史才对下一次请求合法
                        WriteAbortedToolResults(context, iterationResult.ToolCalls, scheduled.OriginalIndex, iterationResult.Content);
                        throw new OperationCanceledException(cancellationToken);
                    }

                    // TASK102/TASK132 轮次闸门：记录选择 → 更新状态机（计数/熔断/申诉）→ 把推荐与熔断提示并入工具结果
                    // 报错的闸门调用（参数非法等）不算有效选择，不能推进状态机，否则会误记一次失败自验
                    if (!toolResult.IsError && RoundGatePolicy.TryReadInvocation(toolCall.ToolName, toolCall.Arguments, toolCall.RawArguments, out var gateInvocation)) {
                        var gateStep = roundGateSession.Record(gateInvocation);
                        toolResult = AppendRoundGateAdvisory(toolResult, gateStep);
                        _logger?.LogInformation("[RoundGate] choice={Choice} recommended={Recommended} appeal={IsAppeal} fuse={Fuse}",
                            gateStep.Choice.ToValue(), gateStep.Recommendation.Choice.ToValue(),
                            gateStep.IsAppeal, gateStep.Fuse?.ForcedChoice.ToValue() ?? "-");
                    }

                    context.PublishOutput(QueryChunkFactory.BuildToolCallEndChunk(toolCall.ToolName, toolCall.ToolCallId, toolResult, callNumber));

                    // 将工具结果添加到对话历史（assistant 文本与工具调用同轮保留，对齐 chat 循环）
                    await AddToolResultToHistory(context, toolCall, toolResult, iterationResult.Content).ConfigureAwait(false);

                    // TASK071-C6 — 结构化输出捕获：对齐 TS QueryEngine structuredOutputFromTool
                    // 合成工具验证通过时 ToolResult.StructuredOutput 携带验证数据，捕获到 context 供 result 消息填充
                    if (toolResult.StructuredOutput is { } structuredOutput) {
                        context.StructuredOutputFromTool = structuredOutput;
                    }

                    // TASK071-C6 — 合成工具调用计数 + 重试上限（对齐 TS MAX_STRUCTURED_OUTPUT_RETRIES）
                    if (toolCall.ToolName == SystemToolNameEnumConstants.SyntheticOutput) {
                        context.StructuredOutputCallCount++;
                        if (context.StructuredOutputCallCount >= context.MaxStructuredOutputRetries) {
                            _logger?.LogWarning("[QueryEngine] StructuredOutput 合成工具调用次数超限: {Count}/{Max}",
                                context.StructuredOutputCallCount, context.MaxStructuredOutputRetries);
                            loopState.Transit(QueryLoopOperation.Fail);
                            context.PublishOutput(QueryChunkFactory.BuildStructuredOutputRetryExhaustedErrorChunk(context.MaxStructuredOutputRetries));
                            return;
                        }
                    }

                    // 子代理 usage 累计 — agent 工具的 ToolResult.Usage 携带子代理 token 用量（含缓存命中）
                    if (toolResult.Usage is { } subagentUsage) {
                        totalInputTokens += subagentUsage.PromptTokens;
                        totalOutputTokens += subagentUsage.CompletionTokens;
                        totalCacheRead += subagentUsage.CacheReadInputTokens;
                        totalCacheCreation += subagentUsage.CacheCreationInputTokens;
                        totalReasoning += subagentUsage.ReasoningTokens;
                    }

                    // 工具调用后钩子（内容替换预算检查、递减回报检测、历史裁剪、空闲提醒等）
                    foreach (var hook in context.AfterToolCallHooks) {
                        await hook(context, cancellationToken).ConfigureAwait(false);
                    }

                    if (context.ShouldBreak) {
                        stopProcessing = true;
                        break;
                    }
                }

                // 工具调用序列循环检测 — 本批工具结果已写入历史，注入警告后进入下一轮。
                if (HandleToolCallLoop(context, scheduledToolCalls.GetRange(batchStart, batchEnd - batchStart), loopDetection, ref loopWarningCount, ref lastToolSignature, ref repeatedToolCount)) {
                    loopState.Transit(QueryLoopOperation.Fail);
                    return;
                }
                batchStart = batchEnd;
            }

            loopState.Transit(QueryLoopOperation.ToolsCompleted);
            if (context.ShouldBreak) {
                loopState.Transit(QueryLoopOperation.Fail);
                break;
            }
            loopState.Transit(QueryLoopOperation.ObservationCompleted);
        }

        if (!loopState.IsTerminal) {
            loopState.Transit(QueryLoopOperation.Fail);
        }
        _logger?.LogWarning("[QueryEngine] 达到最大工具调用次数限制: {Max}", _config.MaxToolCallIterations);
        context.PublishOutput(QueryChunkFactory.BuildMaxIterationErrorChunk(_config.MaxToolCallIterations));
    }

    /// <summary>
    /// 创建本次查询的感知会话 — 未启用/未装配感知源时返回 null（保持旧行为）。
    /// </summary>
    /// <param name="context">查询上下文。</param>
    /// <returns>感知会话或 null。</returns>
    private PerceptionSession? CreatePerceptionSession(QueryMiddlewareContext context) {
        if (!JccFeatureFlags.PerceptionEnabled) {
            Diag.WriteLine("[PERCEPTION] disabled by JCC_PERCEPTION");
            return null;
        }

        if (_serviceProvider is null) {
            Diag.WriteLine("[PERCEPTION] skipped: no service provider");
            return null;
        }

        var sources = _serviceProvider.GetService<IEnumerable<IPerceptionSource>>();
        if (sources is null) {
            Diag.WriteLine("[PERCEPTION] skipped: IPerceptionSource enumeration unavailable");
            return null;
        }

        var sourceList = sources.ToList();
        if (sourceList.Count == 0) {
            Diag.WriteLine("[PERCEPTION] skipped: no sources registered");
            return null;
        }

        var hasBackgroundDigest = context.ChatHistory.Any(message =>
            message.Role == MessageRole.User
            && (message.Content?.StartsWith(IBackgroundStatusDigest.MessageOpenTag, StringComparison.Ordinal) == true
                || message.Content?.StartsWith(PerceptionSession.MessageOpenTag, StringComparison.Ordinal) == true));
        Diag.WriteLine($"[PERCEPTION] session sources={sourceList.Count} backgroundAlreadyInjected={hasBackgroundDigest}");
        return new PerceptionSession(sourceList, hasBackgroundDigest);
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







