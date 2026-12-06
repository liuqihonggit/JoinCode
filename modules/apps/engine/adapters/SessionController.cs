namespace JoinCode.Adapters;

/// <summary>
/// 传输无关的会话驱动器 — 统一事件消费逻辑。
/// 从 CliSession 的 StreamResponseAsync 中提取共享逻辑。
/// </summary>
public sealed class SessionController {
    private readonly IChatService _chatService;
    private readonly IEventConsumer _consumer;
    private readonly TurnDiffService _turnDiffService;

    /// <summary>本回合是否有实质产出（空回合防御判定 — 工具调用/子代理事件置位、回合开始复位；文本/思考经长度判定不入此标记）。</summary>
    private bool _hasSubstantiveOutput;
    /// <summary>本回合 Done 权威 usage 快照（TASK070 C4 — 自动压缩阈值判定的 token 数据源，
    /// 与 EmitContextUsage 同源；回合开始复位防跨回合泄漏）。</summary>
    private TokenUsage? _lastDoneUsage;
    /// <summary>本回合 LLM 终止原因（end_turn/max_tokens/content_filter/tool_calls），空回合防御时用于精准错误消息。</summary>
    private string? _lastStopReason;
    /// <summary>最近一次自动压缩后台任务（TASK070 — internal 测试观察点：单测 await 它消除 fire-and-forget 时序不确定性）。</summary>
    internal Task? LastAutoCompactTask { get; private set; }
    /// <summary>主代理链的 SessionStart hook 共享标记（每会话一次，ADR 0165 — 控制器改为每查询实例后仍需跨查询幂等）。</summary>
    private readonly ISessionStartHookState _sessionStartHookState;

    /// <summary>本次 StreamResponseAsync 的 LLM 调用轮次数（每次 onDone 递增，回合开始复位；对齐 ClaudeCode SDK num_turns 语义）。</summary>
    private int _totalTurns;
    /// <summary>本回合总成本美元（对齐 ClaudeCode SDK total_cost_usd 语义）。</summary>
    private decimal _lastCostUsd;
    /// <summary>本回合 API 耗时毫秒（对齐 ClaudeCode SDK duration_api_ms 语义）。</summary>
    private long _lastApiDurationMs;
    /// <summary>本回合工具调用记录（工具名+callId），用于 onDone 时构造 tool_use_summary 事件。</summary>
    private readonly List<(string ToolName, string? CallId)> _turnToolCalls = [];
    private readonly string _sessionId;
    private readonly IServiceProvider? _serviceProvider;
    private readonly IClockService _clock;
    private readonly AgentBase? _mainAgent;
    private readonly Action<HookExecutionEvent>? _hookEventHandler;
    private readonly Action<RateLimitSnapshot>? _rateLimitHandler;

    /// <summary>会话是否正在运行</summary>
    public bool IsRunning { get; private set; } = true;

    /// <summary>最后一次响应文本</summary>
    public string LastResponse { get; private set; } = string.Empty;

    /// <summary>本次 StreamResponseAsync 的 LLM 调用轮次数（对齐 ClaudeCode SDK num_turns 语义）</summary>
    public int TotalTurns => _totalTurns;

    /// <summary>本回合 Done 权威 usage 快照（对齐 ClaudeCode SDK usage 语义）</summary>
    public JoinCode.Abstractions.LLM.Chat.TokenUsage? LastUsage => _lastDoneUsage;

    /// <summary>本回合总成本美元（对齐 ClaudeCode SDK total_cost_usd 语义）</summary>
    public decimal LastCostUsd => _lastCostUsd;

    /// <summary>本回合 API 耗时毫秒（对齐 ClaudeCode SDK duration_api_ms 语义）</summary>
    public long LastApiDurationMs => _lastApiDurationMs;

    /// <summary>本回合停止原因（对齐 ClaudeCode SDK stop_reason 语义）</summary>
    public string? LastStopReason => _lastStopReason;

    /// <summary>本回合结构化输出（对齐 ClaudeCode SDK structured_output 语义）</summary>
    public System.Text.Json.JsonElement? LastStructuredOutput { get; private set; }

    /// <summary>本回合查询身份（ADR 0165 / TASK137）— 宿主据此给对外事件归因；未开始回合时为 null。</summary>
    public string? LastQueryId { get; private set; }

    /// <summary>聊天服务</summary>
    public IChatService ChatService => _chatService;

    /// <summary>
    /// 构造函数 — 注入聊天服务、事件消费者、轮次差异服务及可选依赖
    /// </summary>
    /// <param name="chatService">聊天服务，用于流式事件推送</param>
    /// <param name="consumer">事件消费者，接收文本/工具/思考等事件</param>
    /// <param name="turnDiffService">轮次差异服务，记录文件编辑用于差异展示</param>
    /// <param name="sessionId">会话标识，用于思考内容持久化与崩溃快照</param>
    /// <param name="serviceProvider">服务提供者，可选，用于解析主代理路径依赖</param>
    /// <param name="clock">时钟服务，可选，默认使用系统时钟</param>
    /// <param name="mainAgent">主代理实例，可选，非空时走主代理执行路径</param>
    public SessionController(
        IChatService chatService,
        IEventConsumer consumer,
        TurnDiffService turnDiffService,
        string sessionId,
        IServiceProvider? serviceProvider = null,
        IClockService? clock = null,
        AgentBase? mainAgent = null,
        ISessionStartHookState? sessionStartHookState = null) {
        _chatService = chatService;
        _consumer = consumer;
        _turnDiffService = turnDiffService;
        _sessionId = sessionId;
        _serviceProvider = serviceProvider;
        _clock = clock ?? SystemClockService.Instance;
        _mainAgent = mainAgent;
        // TASK135 B2 — 默认取容器里的单例：ClearCommand 等显式跑过 hook 的入口要能 MarkRan 同一实例
        _sessionStartHookState = sessionStartHookState
            ?? serviceProvider?.GetService<ISessionStartHookState>()
            ?? new SessionStartHookState();

        // TASK070 E2/DSG046 — 重试感知绑定：主代理 BuildChatOptions → QueryOptions.OnRetry →
        // QueryEngine 指数退避重试前回调 → consumer.OnRetry 上屏（未注入 notifier = 静默重试旧行为）。
        if (_mainAgent is not null) {
            _mainAgent.RetryNotifier = notification =>
                _consumer.OnRetry(notification.Reason, notification.Attempt, notification.MaxRetries, notification.DelayMs);

            // 主代理路径绕过 QueryLoopMiddleware — 后台通知在每轮迭代步首注入查询历史，并阻止收尾丢掉回调
            if (_serviceProvider?.GetService<IAgentNotificationQueue>() is { } notificationQueue) {
                _mainAgent.IterationStartInjector = (history, _) => {
                    // ADR 0165 — 按顶层消费者排空（null = 所有目标桶），不再按 _mainAgent.UniqueId：
                    // 主代理改为每查询新建后 UniqueId 每回合都变，用它做桶键会让「上一回合启动的
                    // 后台 agent 完成通知」落进无人消费的桶；主代理本就是唯一的顶层消费者。
                    foreach (var text in notificationQueue.DrainFormatted()) {
                        history.AddUserMessage(text);
                        Diag.WriteLine($"[BACKGROUND-NOTIFY] 轮内注入进入主代理历史 长度={text.Length}");
                    }
                    return Task.CompletedTask;
                };
                _mainAgent.HasPendingIterationInput = () => notificationQueue.HasPendingNotifications;
            }
        }

        // TASK073 Phase 3 — Hook 事件桥接：IHookOrchestrator → HookExecutionEvent → IEventConsumer 回调
        // 注册 handler 将 Hook 生命周期事件转发到 NDJSON 输出
        var hookOrchestrator = serviceProvider?.GetService<IHookOrchestrator>();
        if (hookOrchestrator is not null) {
            _hookEventHandler = evt => {
                switch (evt) {
                    case HookStartedEvent started:
                        _consumer.OnHookStarted(started.HookId, started.HookName, started.HookEvent.ToString());
                        break;
                    case HookProgressEvent progress:
                        _consumer.OnHookProgress(progress.HookId, progress.HookName, progress.HookEvent.ToString(), progress.Stdout, progress.Stderr);
                        break;
                    case HookResponseEvent response:
                        _consumer.OnHookResponse(response.HookId, response.HookName, response.HookEvent.ToString(), response.Output, response.Stdout, response.Stderr, response.ExitCode, response.Outcome.ToString());
                        break;
                }
            };
            hookOrchestrator.RegisterHookEventHandler(_hookEventHandler);
        }

        // TASK073 Phase 3 — RateLimit 事件桥接：IRateLimitTracker → IEventConsumer.OnRateLimit
        var rateLimitTracker = serviceProvider?.GetService<IRateLimitTracker>();
        if (rateLimitTracker is not null) {
            _rateLimitHandler = snapshot => {
                var status = snapshot.RequestRemaining switch {
                    <= 0 => "rejected",
                    <= 10 => "allowed_warning",
                    _ => "allowed"
                };
                long? resetsAtUnix = snapshot.RequestResetsAt.HasValue
                    ? new DateTimeOffset(snapshot.RequestResetsAt.Value).ToUnixTimeSeconds()
                    : null;
                _consumer.OnRateLimit(status, resetsAtUnix, null);
            };
            rateLimitTracker.RegisterUpdateHandler(_rateLimitHandler);
        }

        // TASK073 Phase 4 — ElicitationComplete 事件桥接：IRemoteClientManager → IEventConsumer.OnElicitationComplete
        // MCP 服务器发送 notifications/elicitation_complete 通知时（URL 模式 elicitation 完成），
        // RemoteClientManager 触发 ElicitationCompleteReceived 事件 → 转发到 NDJSON 输出
        var remoteClientManager = serviceProvider?.GetService<IRemoteClientManager>();
        if (remoteClientManager is not null) {
            remoteClientManager.ElicitationCompleteReceived += OnElicitationCompleteReceived;
        }
    }

    /// <summary>
    /// ElicitationComplete 事件处理器 — 将 MCP 引导完成通知转发到 IEventConsumer.OnElicitationComplete
    /// </summary>
    private void OnElicitationCompleteReceived(object? sender, ElicitationCompleteEventArgs e) {
        _consumer.OnElicitationComplete(e.ClientId, e.ElicitationId);
    }

    /// <summary>
    /// 停止会话
    /// </summary>
    public void Stop() => IsRunning = false;

    /// <summary>
    /// 流式处理用户输入 — 统一的事件消费逻辑
    /// </summary>
    public async Task<SessionTurnResult> StreamResponseAsync(string input, CancellationToken cancellationToken) {
        // ADR 0167 — 本回合的会话代次在入口钉住。CLI 侧 controller 长生命周期（一次构造多次回合），
        // `/clear` 换代后 _sessionId 会过期；TUI 侧每查询新建 controller，两者都取「当前指针」的快照。
        var turnSessionId = _serviceProvider?.GetService<IChatContextManager>()?.SessionId ?? _sessionId;
        using var queryScope = Core.Context.ChatQueryScope.Enter(sessionId: turnSessionId);
        // TASK137 — 本回合查询身份外泄给宿主：NDJSON/SDK 出口按它归因
        LastQueryId = queryScope.QueryId;

        // 发送提醒注入 — system-reminder 形态追加到消息末尾（10 分钟冷却；斜杠命令在 EngineSession 层已分流，
        // 此处兜底判定）。CurrentInput（LLM prompt）与 AddUserMessageAsync（历史落库）同源生效。
        input = SendReminderInjector.Instance.Append(input);

        if (_consumer is IResettableEventConsumer resettable)
            resettable.Reset();

        // TASK073 Phase 2: 会话状态变更 — idle → running（在 Reset 之后调用，避免 EnsureSystemInit 被重置导致重复输出）
        _consumer.OnSessionStateChanged("running");

        // TASK135 — 本回合 hook 旁白出口：一切 hook 事件（UserPromptSubmit 走既有两条链，通道内跳过）
        // 的 systemMessage 都在这里落到用户可见的 SystemNotice；只上屏、不进 fullResponse。
        // 捕获覆盖本方法所有 return/catch 出口，回合结束后到达的后台 hook 因上下文无捕获而静默丢弃。
        using var hookNoticeCapture = HookSystemMessageChannel.BeginCapture(notice => {
            Diag.WriteLine($"[HOOK-NOTICE] {notice.Length} chars");
            _consumer.OnSystemNotice(notice);
        });

        var fullResponse = new StringBuilder();
        var thinkingContent = new StringBuilder();
        var lastModelId = (string?)null;
        var requestTimestamp = _clock.GetUtcNow();

        var apiTimeoutMs = ParseApiTimeoutMs();
        LogApiTimeoutOnce(apiTimeoutMs);
        using var timeoutCts = TimeoutHelper.CreateLinkedTimeout(cancellationToken, TimeSpan.FromMilliseconds(apiTimeoutMs));
        var timeoutToken = timeoutCts.Token;
        var hasReceivedEvent = false;
        _hasSubstantiveOutput = false;
        _lastDoneUsage = null;
        _lastStopReason = null;
        LastStructuredOutput = null;
        _totalTurns = 0;

        try {
            if (_mainAgent is not null) {
                // TASK130-A6 — 主链会话初始化：chatinit-pipeline（context-load / cost-restore /
                // config-change / session-start-hook）只在无主代理的 ChatService 回落链里被触发
                // （ChatService.InitializeCoreAsync → admin Initialize），主链上从未执行过 ——
                // 症状就是「SessionStart hook 配了也不跑」。这里按会话补一次，幂等由字段保证。
                await EnsureSessionStartHookAsync(turnSessionId, timeoutToken).ConfigureAwait(false);

                // Bug 19 根因 A 修复：startCount 基于含系统提示词的快照计数，与 GetMessageListAsync 索引空间一致
                var contextManagerForCount = _serviceProvider?.GetService<IChatContextManager>();
                var startSnapshot = contextManagerForCount is not null
                    ? await contextManagerForCount.GetMessageListAsync(timeoutToken).ConfigureAwait(false)
                    : null;
                // P2 修复：按「排除 System 后的对话消息数」记录基线 — 回合中会注入新的动态 System 消息
                //（插在列表前部），用含 System 的总数做索引会让差量起点错位，上一轮 assistant 被重复落盘。
                var startCount = startSnapshot?.Count(static m => m.Role != MessageRole.System) ?? 0;

                var preprocess = await PreProcessMainAgentAsync(input, turnSessionId, timeoutToken).ConfigureAwait(false);
                if (preprocess.Blocked) {
                    // TASK130-A5 — UserPromptSubmit hook 阻断：与回落管道 return false 同语义（不进模型）
                    return SessionTurnResult.Error("请求被 UserPromptSubmit hook 阻止", string.Empty);
                }

                if (preprocess.PromptInjection is { Length: > 0 } injection) {
                    _consumer.OnText(injection + "\n\n");
                }
                if (preprocess.ModalityInjection is { Length: > 0 } modalityInjection) {
                    _consumer.OnText(modalityInjection + "\n");
                }

                var auditLogger = _serviceProvider?.GetService<ILogger<SessionController>>();
                auditLogger?.LogInformation("[Audit] User: {Message}", input.Length > 200 ? string.Concat(input.AsSpan(0, 200), "...") : input);

                var sw = System.Diagnostics.Stopwatch.StartNew();
                _mainAgent.CurrentInput = input;
                // DSG041 批2 — 子代理事件通道：主代理路径回合级作用域（对齐 QueryLoopMiddleware 先例 —
                // 作用域覆盖 QueryEngine 工具执行段，Agent 工具中间件 Emit 的子代理事件进通道；
                // chunk 循环逐拍排空直投 ProcessEvent[批1 分流已就绪]，不经 chunk 转换层）
                var subAgentChannel = new SubAgentEventChannel();
                using (var subAgentScope = subAgentChannel.EnterScope()) {
                    await foreach (var chunk in _mainAgent.ExecuteStreamAsync(timeoutToken).ConfigureAwait(false)) {
                        hasReceivedEvent = true;
                        var evt = AgentStreamChunkAdapter.ToChatStreamEvent(chunk);
                        if (evt is null) {
                            DrainSubAgentEvents(subAgentChannel, fullResponse, thinkingContent);
                            continue;
                        }
                        DrainSubAgentEvents(subAgentChannel, fullResponse, thinkingContent);
                        var mid = ProcessEvent(evt, fullResponse, thinkingContent);
                        if (mid is not null) lastModelId = mid;
                        if (chunk.Type == AgentStreamChunkType.Complete)
                            ApplyCompletionChunk(chunk);
                    }
                }

                // 末批冲刷（循环结束后通道可能仍有缓冲事件）+ 完成标记（迟到 Emit 静默丢弃防泄漏）
                DrainSubAgentEvents(subAgentChannel, fullResponse, thinkingContent);
                subAgentChannel.Complete();
                sw.Stop();

                if (ShouldShowTurnDuration() || Diag.IsDebugLog) {
                    _consumer.OnTimingSummary($"Total: {sw.ElapsedMilliseconds}ms");
                }

                auditLogger?.LogInformation("[Audit] Assistant: {Chars} chars, Model={Model}", fullResponse.Length, lastModelId);

                await PostProcessMainAgentAsync(preprocess.PreprocessResult, fullResponse.ToString(), startCount, lastModelId, turnSessionId, cancellationToken).ConfigureAwait(false);
            } else {
                await foreach (var evt in _chatService.StreamWithEventsAsync(input, timeoutToken, _consumer).ConfigureAwait(false)) {
                    hasReceivedEvent = true;
                    var mid = ProcessEvent(evt, fullResponse, thinkingContent);
                    if (mid is not null) lastModelId = mid;
                }
            }

            LastResponse = fullResponse.ToString();

            // 等待思考内容持久化完成，避免 fire-and-forget 丢失
            await StoreThinkingIfAnyAsync(thinkingContent, lastModelId, turnSessionId, cancellationToken).ConfigureAwait(false);

            // TASK070 C4/DSG046 — 回合终态自动压缩判定（对齐 TS autoCompact.ts:241-351 回合末触发）：
            // Done 权威 usage + ICompactService.ShouldAutoCompact 阈值命中时，压缩异步执行不阻塞 idle 返回。
            TryTriggerAutoCompact(_lastDoneUsage);

            // 空回合防御（修复：流式超时重试后拿到空流被当成功静默返回 — TUI 傻等无消息无错误）：
            // 无文本 + 无思考 + 无工具调用 = 全空产出，判 Error 带诱导（重试提示）；
            // 工具回合/思考回合文本空属合法半产出（onToolEnd/onThinking 已独立消费），不误判。
            // 例外：finish_reason=stop 表示流正常结束，空内容是合法 API 响应（模型可返回空），返回 Success。
            if (LastResponse.Length == 0 && thinkingContent.Length == 0 && !_hasSubstantiveOutput) {
                // Bug 29 修复：超时令牌已取消 + 空产出 = 超时（TaskCanceledException 在 LLM 层被吞没返回空流，
                // 未传播到 catch(OperationCanceledException)，需在此兜底判定超时）
                if (timeoutCts.IsCancellationRequested)
                    return SessionTurnResult.Timeout(apiTimeoutMs);
                // finish_reason=stop/end_turn 表示流正常结束，空内容是合法 API 响应（模型可返回空），返回 Success。
                if (_lastStopReason is "stop" or "end_turn" or "stop_sequence")
                    return SessionTurnResult.Success(LastResponse, requestTimestamp);
                var emptyMsg = _lastStopReason switch {
                    "content_filter" => "模型回复被安全过滤（content_filter）。请调整请求内容后重试，或切换模型/供应商。",
                    "max_tokens" => "模型回复因达到最大 token 限制被截断（length）。请增大 max_tokens 或精简请求后重试。",
                    _ => "模型返回空回复（无文本/思考/工具产出）。可能为请求过大超时或供应商响应异常，请重试或切换模型/供应商。"
                };
                return SessionTurnResult.Error(emptyMsg, partialResponse: string.Empty);
            }

            // TASK073 Phase 4 — 文件持久化事件：回合结束后通知 SDK 消费方 transcript 已落盘
            // 对齐基准侧 print.ts:2256-2272 — 回合结束后触发 system/files_persisted 事件
            _consumer.OnFilesPersisted(
                files: [new JoinCode.Abstractions.Interfaces.PersistedFileInfo($"{turnSessionId}/transcript.jsonl", "")],
                failed: null
            );

            return SessionTurnResult.Success(LastResponse, requestTimestamp);
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !hasReceivedEvent) {
            await StoreThinkingIfAnyAsync(thinkingContent, lastModelId, turnSessionId, CancellationToken.None).ConfigureAwait(false);
            return SessionTurnResult.Timeout(apiTimeoutMs);
        } catch (OperationCanceledException) {
            LastResponse = fullResponse.ToString();
            await StoreThinkingIfAnyAsync(thinkingContent, lastModelId, turnSessionId, CancellationToken.None).ConfigureAwait(false);
            return SessionTurnResult.FromCancellation(LastResponse);
        } catch (Exception ex) {
            LastResponse = fullResponse.ToString();
            await StoreThinkingIfAnyAsync(thinkingContent, lastModelId, turnSessionId, CancellationToken.None).ConfigureAwait(false);

            var crashStore = _serviceProvider?.GetService<ICrashSnapshotStore>();
            if (crashStore is not null && ex is not OperationCanceledException) {
                try {
                    crashStore.Add(new CrashSnapshot(
                        fenceName: "MainAgent",
                        severity: CrashSeverity.Error,
                        exception: ex,
                        executionContext: new CrashExecutionContext { SessionId = turnSessionId }));
                } catch (Exception snapshotEx) {
                    _serviceProvider?.GetService<ILogger<SessionController>>()?.LogWarning(snapshotEx, "[SessionController] 崩溃快照保存失败");
                }
            }

            if (ex is AggregateException aggEx) {
                var innerMessages = aggEx.InnerExceptions
                    .Select(e => e?.Message)
                    .Where(m => !string.IsNullOrEmpty(m))
                    .Distinct();
                var combined = string.Join("; ", innerMessages);
                return SessionTurnResult.Error($"流式和非流式请求均失败：{combined}", LastResponse, originalException: ex);
            }
            if (ex is JoinCode.Abstractions.Exceptions.ApiException apiEx)
                return SessionTurnResult.Error(apiEx.Message, LastResponse, apiEx.ErrorCode, apiEx.IsRetryable, ex);
            if (ex is JoinCode.Abstractions.Exceptions.WorkflowException wfEx)
                return SessionTurnResult.Error(wfEx.Message, LastResponse, wfEx.ErrorCode, originalException: ex);
            return SessionTurnResult.Error(ex.Message, LastResponse, originalException: ex);
        } finally {
            // TASK073 Phase 2: 会话状态变更 — running → idle
            _consumer.OnSessionStateChanged("idle");
        }
    }

    /// <summary>
    /// 排空子代理事件通道并直投 ProcessEvent（DSG041 批2 — chunk 循环逐拍调用；
    /// 子代理事件带 AgentId 走 RouteSubagentEvent 分流，主对话零影响）
    /// </summary>
    private void DrainSubAgentEvents(SubAgentEventChannel channel, StringBuilder fullResponse, StringBuilder thinkingContent) {
        foreach (var subEvent in channel.TryDrain()) {
            ProcessEvent(subEvent, fullResponse, thinkingContent);
        }
    }

    /// <summary>
    /// 应用 Complete 类型 chunk 的汇总字段到本回合状态（num_turns/cost/api_duration/stop_reason）。
    /// 提取为方法消除 JCC1009 if 嵌套过深（foreach → if → if → if 三层）。
    /// </summary>
    internal void ApplyCompletionChunk(AgentStreamChunk chunk) {
        if (chunk.TotalTurns > 0)
            _totalTurns = chunk.TotalTurns;
        _lastCostUsd = chunk.CostUsd;
        if (chunk.ExecutionTimeMs is { } apiMs)
            _lastApiDurationMs = apiMs;
        if (!string.IsNullOrEmpty(chunk.StopReason))
            _lastStopReason = chunk.StopReason;
        if (chunk.StructuredOutput is { } structuredOutput)
            LastStructuredOutput = structuredOutput;
    }

    /// <summary>
    /// 处理单个 ChatStreamEvent — 子代理活动事件（AgentId 非 null）前置分流到子代理回调（DSG041 批1），
    /// 其余分发到 IEventConsumer 既有回调，返回 Done 事件的 modelId（否则 null）
    /// </summary>
    private string? ProcessEvent(ChatStreamEvent evt, StringBuilder fullResponse, StringBuilder thinkingContent) {
        string? modelId = null;
        if (RouteSubagentEvent(evt)) {
            _hasSubstantiveOutput = true;
            return null;
        }

        evt.Switch(
            onText: content => {
                if (content.Length > 0) fullResponse.Append(content);
                _consumer.OnText(content);
            },
            onThinking: thinking => {
                // TASK069 #18 — 脱敏思考块无文本，单独通知（UI 渲染 "✻ Thinking…" 存根）
                if (evt.IsRedacted) {
                    _consumer.OnThinkingRedacted();
                    return;
                }

                if (thinking.Length > 0) thinkingContent.Append(thinking);
                _consumer.OnThinking(thinking);
            },
            onToolStart: (toolName, callId, arguments) => {
                _hasSubstantiveOutput = true;
                _consumer.OnToolStart(toolName, callId, arguments);
            },
            onToolEnd: (toolName, resultText, callId, isToolError, structuredPatch) => {
                _consumer.OnToolEnd(toolName, resultText, callId, isToolError, structuredPatch, evt.ToolErrorCode);
                _turnToolCalls.Add((toolName, callId));
                RecordToolCallForTurnDiff(toolName, resultText, structuredPatch);
            },
            onToolProgress: (toolName, progressType, progressMessage) => {
                _consumer.OnToolProgress(toolName, progressType, progressMessage, evt.ElapsedTimeMs);
            },
            onLoopDetected: (triggerCount, loopStartIndex, repeatedPattern) => {
                _consumer.OnLoopDetected(triggerCount, loopStartIndex, repeatedPattern);
            },
            onTimingSummary: summary => {
                _consumer.OnTimingSummary(summary);
            },
            onDone: (usage, mid) => {
                modelId = mid;
                _totalTurns++;
                _consumer.OnDone(usage, mid, evt.StopReason);
                EmitContextUsage(usage);
                if (usage is { PromptTokens: > 0 })
                    _lastDoneUsage = usage;
                _lastStopReason = evt.StopReason;
                if (_turnToolCalls.Count > 0) {
                    var summary = string.Join(", ", _turnToolCalls.Select(tc => tc.ToolName));
                    var toolUseIds = new List<string>();
                    foreach (var tc in _turnToolCalls) {
                        if (tc.CallId is not null)
                            toolUseIds.Add(tc.CallId);
                    }
                    _consumer.OnToolUseSummary(summary, toolUseIds.Count > 0 ? toolUseIds : null);
                    _turnToolCalls.Clear();
                }
            },
            // TASK130-A5 — SystemNotice 旁白：只上屏，不进 fullResponse（否则污染上下文历史）。
            // 此前未传该回调 → Switch 静默丢弃，hook systemMessage 即便产出也到不了用户。
            onSystemNotice: notice => _consumer.OnSystemNotice(notice));
        return modelId;
    }

    /// <summary>缺省上下文窗口兜底（对齐 ChatContextManager.DefaultContextWindowResolver 的 200K）。</summary>
    private const int DefaultContextWindowTokens = 200_000;

    /// <summary>
    /// 回合耗时显示判定 — WorkflowConfig.ShowTurnDuration（对齐 TS 默认 true）；
    /// sp 不可用或未注册 WorkflowConfig 时默认 true，debuglog 开启时强制显示。
    /// </summary>
    private bool ShouldShowTurnDuration() =>
        _serviceProvider?.GetService<WorkflowConfig>()?.ShowTurnDuration ?? true;

    /// <summary>
    /// 发射上下文余量事件（M8-7 — Done 权威 usage 快照口径）：PromptTokens 即当前上下文窗口占用；
    /// 窗口优先 IContextWindowResolver（不可达兜底 200K），percentLeft 走 ICompactService.CalculateWarningState
    /// 权威阈值算法（不可达时朴素窗口百分比兜底）→ _consumer.OnContextUsage。
    /// usage 为 null 或 PromptTokens=0（mock/无计量路径）不发射，防消费侧噪音。
    /// </summary>
    private void EmitContextUsage(TokenUsage? usage) {
        if (usage is not { PromptTokens: > 0 })
            return;

        var promptTokens = usage.PromptTokens;
        var contextWindowTokens = _serviceProvider?.GetService<IContextWindowResolver>()?.ResolveCurrentContextWindow()
            ?? DefaultContextWindowTokens;
        var percentLeft = _serviceProvider?.GetService<ICompactService>() is { } compact
            ? compact.CalculateWarningState(promptTokens, contextWindowTokens).PercentLeft
            : Math.Max(0, (int)Math.Round((contextWindowTokens - promptTokens) * 100.0 / contextWindowTokens));
        _consumer.OnContextUsage(promptTokens, contextWindowTokens, percentLeft);
    }

    /// <summary>
    /// 自动压缩判定与触发（TASK070 C4/DSG046 — AutoCompactService.ShouldAutoCompact 首个生产调用方）：
    /// usage 缺失 / ICompactService 不可达 / 阈值未达 三重门控静默跳过；命中后压缩后台异步执行
    /// （LLM 摘要含网络调用，不阻塞回合终态返回 — 对齐 DSG046"CompactAsync 异步防阻塞 idle"）。
    /// </summary>
    private void TryTriggerAutoCompact(TokenUsage? usage) {
        if (usage is not { PromptTokens: > 0 })
            return;

        var compact = _serviceProvider?.GetService<ICompactService>();
        if (compact is null)
            return;

        var contextWindowTokens = _serviceProvider?.GetService<IContextWindowResolver>()?.ResolveCurrentContextWindow()
            ?? DefaultContextWindowTokens;
        if (!compact.ShouldAutoCompact(usage.PromptTokens, contextWindowTokens))
            return;

        LastAutoCompactTask = RunAutoCompactAsync(usage.PromptTokens);
    }

    /// <summary>
    /// 后台执行自动压缩 — 摘要生成（CompactPromptTemplate 结构化 9 段式，与 CompactCommand 手动路径同链）
    /// → CompactHistoryAsync 历史压实 → OnCompactCompleted(isAuto:true) 事件上屏；失败仅记日志（回合已成功，不回滚）。
    /// </summary>
    private async Task RunAutoCompactAsync(int promptTokens) {
        try {
            _consumer.OnStatus("compacting");
            var history = await _chatService.GetMessageListAsync(CancellationToken.None).ConfigureAwait(false);
            if (history.Count == 0) {
                _consumer.OnStatus(null);
                return;
            }

            var compactPrompt = Core.Prompts.Templates.Memory.CompactPromptTemplate.GetCompactPrompt(customInstructions: null);
            var rawSummary = await _chatService.SendMessageAsync(compactPrompt, CancellationToken.None).ConfigureAwait(false);
            var summary = Core.Prompts.Templates.Memory.CompactPromptTemplate.FormatCompactSummary(rawSummary ?? "[无摘要]");
            var compressedTokens = summary.Length / 4;

            await _chatService.CompactHistoryAsync(summary, CancellationToken.None).ConfigureAwait(false);

            _consumer.OnCompactCompleted(history.Count, promptTokens, compressedTokens, isAuto: true);
            _consumer.OnStatus(null);
            _serviceProvider?.GetService<ILogger<SessionController>>()?.LogInformation(
                "[SessionController] 自动压缩完成: {Messages} 条消息, {Original} → {Compressed} tokens",
                history.Count, promptTokens, compressedTokens);
        } catch (Exception ex) {
            _consumer.OnStatus(null);
            _serviceProvider?.GetService<ILogger<SessionController>>()?.LogWarning(ex, "[SessionController] 自动压缩失败（回合产出不受影响）");
        }
    }

    /// <summary>
    /// 子代理活动事件前置分流（DSG041 批1 — AgentId 非 null 即子代理事件，路由到三子代理回调）：
    /// AgentStarted → OnSubagentStarted（身份三元组）、AgentFinished → OnSubagentFinished（成败）、
    /// 带 AgentId 的工具事件 → OnSubagentToolUse（工具名 + 摘要；tokenGain 批2 通道接通后填充）。
    /// 返回 true = 已消费（主 Switch 跳过）；false = 主对话事件走既有路径。
    /// </summary>
    private bool RouteSubagentEvent(ChatStreamEvent evt) {
        if (evt.AgentId is not { } agentId) {
            return false;
        }

        switch (evt.Type) {
            case ChatStreamEventType.AgentStarted:
                _consumer.OnSubagentStarted(agentId, evt.AgentName ?? string.Empty, evt.AgentDescription ?? string.Empty, evt.AgentRole);
                return true;
            case ChatStreamEventType.AgentFinished:
                _consumer.OnSubagentFinished(agentId, isError: evt.AgentSuccess is not true, tokenTotal: evt.Usage?.TotalTokens ?? 0, usage: evt.Usage);
                return true;
            case ChatStreamEventType.ToolCallStart:
                _consumer.OnSubagentToolUse(agentId, evt.ToolName ?? string.Empty, evt.ToolArguments ?? string.Empty, tokenGain: 0);
                return true;
            case ChatStreamEventType.ToolCallEnd:
                _consumer.OnSubagentToolUse(agentId, evt.ToolName ?? string.Empty, evt.ToolResultText ?? string.Empty, tokenGain: 0);
                return true;
            case ChatStreamEventType.ToolProgress:
                _consumer.OnSubagentToolUse(agentId, evt.ToolName ?? string.Empty, evt.ProgressMessage ?? string.Empty, tokenGain: 0);
                return true;
            default:
                // 子代理的其他事件类型（Content/Thinking 等）暂不投影 — 消费面仅三回调
                return false;
        }
    }

    /// <summary>
    /// 主代理预处理结果 — 包含预处理结果和注入文本
    /// </summary>
    private sealed record MainAgentPreprocess(
        PreprocessResult? PreprocessResult,
        string? PromptInjection,
        string? ModalityInjection,
        bool Blocked = false);

    /// <summary>
    /// 主代理链的会话级 SessionStart hook — 每会话只执行一次（TASK130-A6）。
    /// </summary>
    /// <remarks>
    /// 先置位再执行：hook 跑的是外部命令，失败或取消都不重试，避免每回合重复产生副作用。
    /// </remarks>
    private async Task EnsureSessionStartHookAsync(string sessionId, CancellationToken ct) {
        if (_serviceProvider is null) return;
        if (!_sessionStartHookState.TryBegin(sessionId)) return;

        var manager = _serviceProvider.GetService<ISessionStartHookManager>();
        if (manager is null) return;

        var store = _serviceProvider.GetService<ISessionStartContextStore>();
        await SessionStartHookRunner.RunAsync(manager, store, sessionId, "tui", logger: null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 主代理路径预处理 — 对齐 PreChatMiddleware + ModalityValidationMiddleware：
    /// 文件上下文 + prompt injection + context 准备 + prompt 状态记录 + 模态验证
    /// </summary>
    private async Task<MainAgentPreprocess> PreProcessMainAgentAsync(string input, string sessionId, CancellationToken ct) {
        if (_serviceProvider is null) return new MainAgentPreprocess(null, null, null);

        var fileContextService = _serviceProvider.GetService<IChatFileContextService>();
        fileContextService?.UpdateFileContext(input);

        var preprocessor = _serviceProvider.GetService<IChatPreprocessor>();
        PreprocessResult? preprocessResult = null;
        if (preprocessor is not null) {
            preprocessResult = await preprocessor.AnalyzeAndInjectAsync(input, ct).ConfigureAwait(false);
            await preprocessor.PrepareContextAsync(input, false, ct).ConfigureAwait(false);
        }

        var contextManager = _serviceProvider.GetService<IChatContextManager>();
        if (contextManager is not null) {
            await contextManager.RecordPromptStateAsync(cancellationToken: ct).ConfigureAwait(false);
            // TASK145 — 预处理完成后读取本轮真实注入的 System 消息（静态前缀 + 动态后缀）与
            // 请求 tools 字段的基础工具清单，供提示词透明化 UI 逐轮展示；读取失败不阻断回合（透明化是旁路能力）
            var messageList = await contextManager.GetMessageListAsync(ct).ConfigureAwait(false);
            var systemPrompt = string.Join("\n\n", messageList
                .Where(static m => m.Role == MessageRole.System && !string.IsNullOrWhiteSpace(m.Content))
                .Select(static m => m.Content));
            if (!string.IsNullOrWhiteSpace(systemPrompt)) {
                var (toolInventory, toolCount) = BuildToolInventory(_mainAgent?.QueryEngine);
                _consumer.OnPromptInjected(new PromptInjectionSnapshot(systemPrompt, toolInventory, toolCount));
            }
        }

        // TASK130-A5 — 主代理路径此前完全不执行 UserPromptSubmit hook（那条 hook 只在无主代理的
        // 回落管道 ChatTelemetryPreHook 里跑），故 additionalContext / systemMessage 在生产主链上从未生效。
        // 这里复用同一执行器：阻断即中止回合，additionalContext 追加到注入文本，systemMessage 走旁白通道。
        var hookOutcome = await JoinCode.App.Middlewares.UserPromptSubmitHookRunner.RunAsync(
            _serviceProvider.GetService<IHookOrchestrator>(), input, sessionId, ct).ConfigureAwait(false);
        if (hookOutcome.Blocked) {
            return new MainAgentPreprocess(preprocessResult, null, null, Blocked: true);
        }

        foreach (var notice in hookOutcome.SystemNotices) {
            _consumer.OnSystemNotice(notice);
        }

        var modalityInjection = DetectModalityMismatch(input);
        var promptInjection = hookOutcome.AdditionalContext is { Length: > 0 } hookContext
            ? string.Join("\n\n", new[] { preprocessResult?.PromptInjectionInfo, hookContext }.Where(s => !string.IsNullOrEmpty(s)))
            : preprocessResult?.PromptInjectionInfo;

        return new MainAgentPreprocess(
            preprocessResult,
            promptInjection,
            modalityInjection);
    }

    /// <summary>
    /// 本轮请求 tools 字段清单（TASK145）— 与 LLM 适配层 BuildBaseTools 同源同过滤：
    /// kernel 插件分组里能在 BaseToolRegistry（请求 tools 字段唯一来源）命中的工具才纳入。
    /// </summary>
    private static (string? Inventory, int Count) BuildToolInventory(IQueryEngine? queryEngine) {
        var kernel = queryEngine?.GetKernel();
        if (kernel is null) return (null, 0);
        var registry = BaseToolRegistry.LoadDefault();
        var sb = new StringBuilder();
        var count = 0;
        foreach (var pluginName in kernel.Plugins.GetPluginNames().OrderBy(static n => n, StringComparer.Ordinal)) {
            if (kernel.Plugins.GetPlugin(pluginName) is not IToolGroup group) continue;
            foreach (var function in group.Functions.OrderBy(static f => f.Name, StringComparer.Ordinal)) {
                var descriptor = registry.Get(function.Name);
                if (descriptor is null) continue;
                sb.AppendLine($"  {function.Name}: {descriptor.Summary}");
                foreach (var parameter in function.Parameters) {
                    var required = parameter.IsRequired ? "必填" : "可选";
                    sb.AppendLine($"    - {parameter.Name} ({ParameterTypeName(parameter.ParameterType)}, {required}): {parameter.Description}");
                }
                count++;
            }
        }
        return count == 0 ? (null, 0) : (sb.ToString(), count);
    }

    /// <summary>参数类型名投影（与 LLM 适配层 JSON Schema 映射同口径；null 视为 string）。</summary>
    private static string ParameterTypeName(Type? type) {
        if (type is null) return "string";
        return Type.GetTypeCode(type) switch {
            TypeCode.Int32 or TypeCode.Int64 => "integer",
            TypeCode.Single or TypeCode.Double or TypeCode.Decimal => "number",
            TypeCode.Boolean => "boolean",
            _ => "string",
        };
    }

    /// <summary>
    /// 检测模态不匹配 — 对齐 ModalityValidationMiddleware
    /// </summary>
    private string? DetectModalityMismatch(string input) {
        if (_serviceProvider is null) return null;

        var modelConfigLoader = _serviceProvider.GetService<IModelConfigLoader>();
        var workflowConfig = _serviceProvider.GetService<WorkflowConfig>();
        if (modelConfigLoader is null || workflowConfig is null) return null;

        var detector = new MediaIntentDetector();
        var detection = detector.Detect(input);
        if (detection.DetectedModalities == ModelModalityKind.None) return null;

        var vendor = workflowConfig.Provider.Vendor;
        var modelId = workflowConfig.Provider.ModelId;
        var modelModalities = modelConfigLoader.GetModalities(vendor, modelId);

        var missing = detection.DetectedModalities & ~modelModalities;
        if (missing == ModelModalityKind.None) return null;

        var missingDesc = ModalityMismatchMessageBuilder.FormatMissingModalities(missing);
        var keywordsDesc = string.Join(", ", detection.MatchedKeywords);
        return ModalityMismatchMessageBuilder.Build(modelId, missing, missingDesc, keywordsDesc);
    }

    /// <summary>
    /// 主代理路径后处理 — 对齐 SaveContextMiddleware + CleanupInjectionsMiddleware：
    /// 回写 assistant 响应 → 持久化上下文 → 清理注入
    /// </summary>
    private async Task PostProcessMainAgentAsync(PreprocessResult? preprocessResult, string assistantResponse, int startCount, string? modelId, string sessionId, CancellationToken ct) {
        if (_serviceProvider is null) return;

        var contextManager = _serviceProvider.GetService<IChatContextManager>();
        if (contextManager is not null) {
            try {
                // 工具轮次回写 — mainAgent 路径此前只回写最终文本，跨轮历史与 transcript 因此丢失
                // assistant(tool_call)/tool(result)（P0/P1）。对齐 QueryLoopMiddleware.PersistMessageAsync 按角色回写完整增量。
                var delta = _mainAgent?.LastTurnChatHistory;
                var baseCount = _mainAgent?.LastTurnBaseCount ?? -1;
                if (delta is not null && baseCount >= 0) {
                    for (var i = baseCount + 1; i < delta.Count; i++) {
                        await PersistMainAgentMessageAsync(contextManager, delta[i], ct).ConfigureAwait(false);
                    }
                } else if (!string.IsNullOrWhiteSpace(assistantResponse)) {
                    await contextManager.AddAssistantMessageAsync(assistantResponse, ct).ConfigureAwait(false);
                }
                await contextManager.SaveContextAsync(ct).ConfigureAwait(false);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                _serviceProvider.GetService<ILogger<SessionController>>()?.LogError(ex, "[SessionController] 上下文保存失败");
            }
        }

        if (preprocessResult is not null) {
            var preprocessor = _serviceProvider.GetService<IChatPreprocessor>();
            if (preprocessor is not null) {
                try {
                    await preprocessor.CleanupInjectionsAsync(
                        preprocessResult.KeywordResult,
                        preprocessResult.SynonymInjectionIds, ct).ConfigureAwait(false);
                } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                    throw;
                } catch (Exception ex) {
                    _serviceProvider.GetService<ILogger<SessionController>>()?.LogError(ex, "[SessionController] 清理注入失败");
                }
            }
        }

        // transcript 增量持久化 — 对齐 TranscriptPersistMiddleware（mainAgent 路径绕过 ChatService 管道，需手动补；
        // 取快照差量 → 过滤空 content → AppendEntriesAsync，含 Worker 进程守卫）
        if (contextManager is null)
            return;
        var transcriptService = _serviceProvider.GetService<ITranscriptService>();
        if (transcriptService is null)
            return;
        var agentRole = Environment.GetEnvironmentVariable(JccEnvVar.AgentRole.ToValue());
        if (string.Equals(agentRole, "worker", StringComparison.OrdinalIgnoreCase))
            return;
        try {
            var snapshot = await contextManager.GetMessageListAsync(ct).ConfigureAwait(false);

            // P2 修复：差量按「排除 System 后的对话消息」切分，避免动态 System 插入导致索引错位重复落盘。
            var conversation = snapshot.Where(static m => m.Role != MessageRole.System).ToList();
            if (conversation.Count <= startCount)
                return;
            var entries = new List<TranscriptEntry>(conversation.Count - startCount);
            for (var i = startCount; i < conversation.Count; i++) {
                var message = conversation[i];
                // Bug 19 根因 B 修复：空 content 的 assistant 消息（工具调用轮次）仍写入 transcript
                var content = message.Content;
                if (string.IsNullOrEmpty(content) && string.Equals(message.Role.ToValue(), "assistant", StringComparison.OrdinalIgnoreCase))
                    content = "(tool call)";
                if (string.IsNullOrEmpty(content))
                    continue;
                entries.Add(new TranscriptEntry {
                    Role = message.Role.ToValue(),
                    Content = content,
                    Timestamp = DateTime.UtcNow,
                    ModelId = modelId,
                });
            }
            if (entries.Count > 0) {
                // ADR 0167 — 落盘目标钉住本回合的会话代次（作用域优先，其次构造时快照），
                // 不读 contextManager.SessionId：回合中途 /clear 换指针会把本回合写到新代。
                await transcriptService.AppendEntriesAsync(sessionId, entries, ct).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            _serviceProvider.GetService<ILogger<SessionController>>()?.LogError(ex, "[SessionController] transcript 写入失败（会话 {SessionId}）", contextManager.SessionId);
        }
    }

    /// <summary>
    /// 回写主代理本轮消息增量 — 对齐 QueryLoopMiddleware.PersistMessageAsync：
    /// assistant(tool_call) 走工具调用消息、tool 走工具结果消息，保证跨轮历史与 transcript 含工具轮次。
    /// </summary>
    private static async Task PersistMainAgentMessageAsync(IChatContextManager contextManager, ApiMessage message, CancellationToken ct) {
        switch (message.Role) {
            case MessageRole.Assistant when message.Metadata.Count > 0:
                await contextManager.AddAssistantToolCallMessageAsync(message.Content, message.Metadata, ct).ConfigureAwait(false);
                break;
            case MessageRole.Assistant:
                if (!string.IsNullOrWhiteSpace(message.Content))
                    await contextManager.AddAssistantMessageAsync(message.Content, ct).ConfigureAwait(false);
                break;
            case MessageRole.Tool:
                await contextManager.AddToolResultMessageAsync(
                    message.Content ?? string.Empty,
                    message.Metadata,
                    message.ContentBlocks.Count > 0 ? message.ContentBlocks : null,
                    ct).ConfigureAwait(false);
                break;
            case MessageRole.User:
                await contextManager.AddUserMessageAsync(message.Content ?? string.Empty, cancellationToken: ct).ConfigureAwait(false);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// 持久化思考内容 — 等待完成并记录失败，避免 fire-and-forget 静默丢失
    /// </summary>
    private async Task StoreThinkingIfAnyAsync(StringBuilder thinkingContent, string? modelId, string sessionId, CancellationToken ct) {
        if (thinkingContent.Length == 0) return;
        var thinkingStore = _serviceProvider?.GetService<IThinkingStore>();
        if (thinkingStore is null) return;
        try {
            await thinkingStore.StoreAsync(sessionId, thinkingContent.ToString(), modelId, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            var logger = _serviceProvider?.GetService<ILogger<SessionController>>();
            logger?.LogError(ex, "[SessionController] 思考内容持久化失败");
        }
    }

    private static int ParseApiTimeoutMs() {
        var env = Environment.GetEnvironmentVariable("JCC_API_TIMEOUT_MS");
        if (int.TryParse(env, out var ms) && ms > 0)
            return ms;
        // 默认 120s（修复：原 10s 对慢推理模型过短 — 巨型请求时代曾在重试后被掐致空回复；
        // 推理型/长思考模型首包常 > 10s，120s 对齐主流 CLI 惯例，
        // 超时兜底已有空回合防御 + Timeout 诱导呈现，不怕过长等待）
        return 120_000;
    }

    private static int _apiTimeoutLogged;
    private void LogApiTimeoutOnce(int apiTimeoutMs) {
        if (Interlocked.Exchange(ref _apiTimeoutLogged, 1) != 0) return;
        var logger = _serviceProvider?.GetService<ILogger<SessionController>>();
        logger?.LogDebug("[SessionController] API timeout: {Ms}ms (JCC_API_TIMEOUT_MS={Env})", apiTimeoutMs, Environment.GetEnvironmentVariable("JCC_API_TIMEOUT_MS") ?? "(未设置)");
    }

    private void RecordToolCallForTurnDiff(string toolName, string? resultText, StructuredPatchHunk[]? structuredPatch) {
        var isFileEdit = toolName is FileToolNameEnumConstants.FileWrite or FileToolNameEnumConstants.FileEdit
            or FileToolNameEnumConstants.FileEditRegex or FileToolNameEnumConstants.FileBatchEdit
            or FileToolNameEnumConstants.FileInsertLines or FileToolNameEnumConstants.FileDeleteLines;
        if (!isFileEdit) return;

        var filePath = ExtractFilePathFromResult(resultText);
        if (filePath is null) return;
        var isNewFile = toolName == FileToolNameEnumConstants.FileWrite;

        if (structuredPatch is not null && structuredPatch.Length > 0)
            _turnDiffService.RecordFileEditWithPatch(filePath, structuredPatch, isNewFile);
        else
            _turnDiffService.RecordFileEdit(filePath, resultText, isNewFile);
    }

    private static string? ExtractFilePathFromResult(string? resultText) {
        if (string.IsNullOrWhiteSpace(resultText)) return null;
        foreach (var line in resultText.AsSpan().EnumerateLines()) {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("File:")) return trimmed.Slice(5).Trim().ToString();
            if (trimmed.StartsWith("filePath:")) return trimmed.Slice(9).Trim().ToString();
        }
        var firstLine = resultText.AsSpan();
        var newlineIdx = firstLine.IndexOf('\n');
        if (newlineIdx > 0) firstLine = firstLine.Slice(0, newlineIdx);
        firstLine = firstLine.Trim();
        if (firstLine.Length > 0 && (firstLine.Contains('/') || firstLine.Contains('\\') || firstLine.EndsWith(".cs")))
            return firstLine.ToString();
        return null;
    }
}

/// <summary>
/// 会话轮次结果
/// </summary>
public sealed class SessionTurnResult {
    /// <summary>是否成功完成</summary>
    public bool Succeeded { get; init; }
    /// <summary>是否因超时而终止</summary>
    public bool TimedOut { get; init; }
    /// <summary>是否因用户取消而终止</summary>
    public bool WasCancelled { get; init; }
    /// <summary>超时毫秒数（仅 TimedOut 时有效）</summary>
    public int TimeoutMs { get; init; }
    /// <summary>错误消息（仅失败时有效）</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>原始异常（仅失败时有效）— vv099：保留类型信息供下游 ClassifyException 递归检查 InnerException</summary>
    public Exception? OriginalException { get; init; }
    /// <summary>错误代码（仅失败时有效）</summary>
    public string? ErrorCode { get; init; }
    /// <summary>错误是否可重试</summary>
    public bool IsRetryable { get; init; }
    /// <summary>响应文本（成功为完整响应，失败为部分响应）</summary>
    public string Response { get; init; } = string.Empty;
    /// <summary>请求时间戳</summary>
    public DateTime RequestTimestamp { get; init; }

    /// <summary>构造成功结果</summary>
    /// <param name="response">完整响应文本</param>
    /// <param name="requestTimestamp">请求时间戳</param>
    /// <returns>成功的会话轮次结果</returns>
    public static SessionTurnResult Success(string response, DateTime requestTimestamp) => new() {
        Succeeded = true,
        Response = response,
        RequestTimestamp = requestTimestamp
    };

    /// <summary>构造超时结果</summary>
    /// <param name="timeoutMs">超时毫秒数</param>
    /// <returns>超时的会话轮次结果</returns>
    public static SessionTurnResult Timeout(int timeoutMs) => new() {
        TimedOut = true,
        TimeoutMs = timeoutMs
    };

    /// <summary>构造取消结果</summary>
    /// <param name="partialResponse">取消前的部分响应文本</param>
    /// <returns>已取消的会话轮次结果</returns>
    public static SessionTurnResult FromCancellation(string partialResponse) => new() {
        WasCancelled = true,
        Response = partialResponse
    };

    /// <summary>构造错误结果</summary>
    /// <param name="errorMessage">错误消息</param>
    /// <param name="partialResponse">错误前的部分响应文本</param>
    /// <param name="errorCode">错误代码，可选</param>
    /// <param name="isRetryable">错误是否可重试，默认 false</param>
    /// <param name="originalException">原始异常，可选 — 保留类型信息供下游递归分类（vv099）</param>
    /// <returns>错误的会话轮次结果</returns>
    public static SessionTurnResult Error(string errorMessage, string partialResponse, string? errorCode = null, bool isRetryable = false, Exception? originalException = null) => new() {
        ErrorMessage = errorMessage,
        ErrorCode = errorCode,
        IsRetryable = isRetryable,
        Response = partialResponse,
        OriginalException = originalException
    };
}

/// <summary>
/// 会话级 SessionStart hook 标记（ADR 0165 / TASK135 B2）— 每查询独立 SessionController 时共享同一实例，
/// 保证 hook **每代**只跑一次；会话翻页（/clear、新会话、工具清空）换代后自动允许新代再跑一次。
/// </summary>
public sealed class SessionStartHookState : ISessionStartHookState {
    private string? _sessionId;
    private int _ran;

    /// <summary>取得本代 SessionStart 的执行权 — 同代只成功一次；sessionId 变化即换代，重置后允许再跑。</summary>
    /// <param name="sessionId">本回合所属会话代次。</param>
    /// <returns>true 表示调用方获得执行权（先置位，失败/取消不重试）。</returns>
    public bool TryBegin(string sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        if (!string.Equals(Volatile.Read(ref _sessionId), sessionId, StringComparison.Ordinal)) {
            // 换代：新代尚未跑过。旧代迟到的回合也会走到这里补跑一次 —— 代价是偶发多一次
            // SessionStart，远小于「新代完全不跑」的代价。
            Interlocked.Exchange(ref _sessionId, sessionId);
            Interlocked.Exchange(ref _ran, 0);
        }

        return Interlocked.Exchange(ref _ran, 1) == 0;
    }

    /// <summary>标记该代已跑过 —— /clear 等显式执行过 SessionStart 的入口调用，
    /// 避免新代首个查询再跑一次 startup 版（hook 输出会被重复注入上下文）。</summary>
    /// <param name="sessionId">已跑过 hook 的会话代次。</param>
    public void MarkRan(string sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        Interlocked.Exchange(ref _sessionId, sessionId);
        Interlocked.Exchange(ref _ran, 1);
    }
}
