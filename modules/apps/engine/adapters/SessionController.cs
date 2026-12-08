namespace JoinCode.Adapters;

/// <summary>
/// 传输无关的会话驱动器 — 统一事件消费逻辑。
/// 从 CliSession 的 StreamResponseAsync 中提取共享逻辑。
/// </summary>
public sealed partial class SessionController {
    private readonly SessionControllerDeps _deps;
    private readonly SessionControllerRunState _run = new();

    /// <summary>本回合是否有实质产出（空回合防御判定 — 工具调用/子代理事件置位、回合开始复位；文本/思考经长度判定不入此标记）。</summary>
    /// <summary>本回合 Done 权威 usage 快照（TASK070 C4 — 自动压缩阈值判定的 token 数据源，
    /// 与 EmitContextUsage 同源；回合开始复位防跨回合泄漏）。</summary>
    /// <summary>本回合 LLM 终止原因（end_turn/max_tokens/content_filter/tool_calls），空回合防御时用于精准错误消息。</summary>
    /// <summary>最近一次自动压缩后台任务（TASK070 — internal 测试观察点：单测 await 它消除 fire-and-forget 时序不确定性）。</summary>
    internal Task? LastAutoCompactTask { get; private set; }
    /// <summary>主代理链的 SessionStart hook 共享标记（每会话一次，ADR 0165 — 控制器改为每查询实例后仍需跨查询幂等）。</summary>

    /// <summary>本次 StreamResponseAsync 的 LLM 调用轮次数（每次 onDone 递增，回合开始复位；对齐 ClaudeCode SDK num_turns 语义）。</summary>
    /// <summary>本回合总成本美元（对齐 ClaudeCode SDK total_cost_usd 语义）。</summary>
    /// <summary>本回合 API 耗时毫秒（对齐 ClaudeCode SDK duration_api_ms 语义）。</summary>
    /// <summary>本回合工具调用记录（工具名+callId），用于 onDone 时构造 tool_use_summary 事件。</summary>
    private readonly string _sessionId;

    /// <summary>后台现状投影（ADR 0198）— 可空：宿主未装配时保持旧行为（不注入摘要）。</summary>
    private readonly IBackgroundStatusDigest? _backgroundDigest;

    /// <summary>本回合是否已注入后台摘要 — 每步会触发 IterationStartInjector，只在首步注入一次。</summary>
    private int _backgroundDigestInjected;

    /// <summary>会话是否正在运行</summary>
    public bool IsRunning { get; private set; } = true;

    /// <summary>最后一次响应文本</summary>
    public string LastResponse { get; private set; } = string.Empty;

    /// <summary>本次 StreamResponseAsync 的 LLM 调用轮次数（对齐 ClaudeCode SDK num_turns 语义）</summary>
    public int TotalTurns => _run.TotalTurns;

    /// <summary>本回合 Done 权威 usage 快照（对齐 ClaudeCode SDK usage 语义）</summary>
    public JoinCode.Abstractions.LLM.Chat.TokenUsage? LastUsage => _run.LastDoneUsage;

    /// <summary>本回合总成本美元（对齐 ClaudeCode SDK total_cost_usd 语义）</summary>
    public decimal LastCostUsd => _run.LastCostUsd;

    /// <summary>本回合 API 耗时毫秒（对齐 ClaudeCode SDK duration_api_ms 语义）</summary>
    public long LastApiDurationMs => _run.LastApiDurationMs;

    /// <summary>本回合停止原因（对齐 ClaudeCode SDK stop_reason 语义）</summary>
    public string? LastStopReason => _run.LastStopReason;

    /// <summary>本回合结构化输出（对齐 ClaudeCode SDK structured_output 语义）</summary>
    public System.Text.Json.JsonElement? LastStructuredOutput { get; private set; }

    /// <summary>本回合查询身份（ADR 0165 / TASK137）— 宿主据此给对外事件归因；未开始回合时为 null。</summary>
    public string? LastQueryId { get; private set; }

    /// <summary>聊天服务</summary>
    public IChatService ChatService => _deps.ChatService;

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
        _deps = new SessionControllerDeps {
            ChatService = chatService,
            Consumer = consumer,
            TurnDiffService = turnDiffService,
            ServiceProvider = serviceProvider,
            Clock = clock ?? SystemClockService.Instance,
            MainAgent = mainAgent,
            SessionStartHookState = sessionStartHookState
                ?? serviceProvider?.GetService<ISessionStartHookState>()
                ?? new SessionStartHookState(),
        };
        _sessionId = sessionId;
        _backgroundDigest = _deps.ServiceProvider?.GetService<IBackgroundStatusDigest>();

        // TASK070 E2/DSG046 — 重试感知绑定：主代理 BuildChatOptions → QueryOptions.OnRetry →
        // QueryEngine 指数退避重试前回调 → consumer.OnRetry 上屏（未注入 notifier = 静默重试旧行为）。
        if (_deps.MainAgent is not null) {
            _deps.MainAgent.Ports.RetryNotifier = notification =>
                _deps.Consumer.OnRetry(notification.Reason, notification.Attempt, notification.MaxRetries, notification.DelayMs);

            // 循环检测策略 — 优先 DI，缺失时用内置信息熵检测器兜底（mainAgent 路径不能无循环保护）
            _deps.MainAgent.Ports.LoopDetectionStrategy ??= _deps.ServiceProvider?.GetService<ILoopDetectionStrategy>()
                ?? new Core.Context.InformationEntropyGuardian();

            // 主代理路径绕过 QueryLoopMiddleware — 后台通知在每轮迭代步首注入查询历史，并阻止收尾丢掉回调
            var notificationQueue = _deps.ServiceProvider?.GetService<IAgentNotificationQueue>();
            if (notificationQueue is not null || _backgroundDigest is not null) {
                _deps.MainAgent.Ports.IterationStartInjector =
                    (history, ct) => InjectMainAgentIterationInputsAsync(history, notificationQueue, ct);
                _deps.MainAgent.Ports.HasPendingIterationInput = () => notificationQueue?.HasPendingNotifications == true;
            }
        }

        // TASK073 Phase 3 — Hook 事件桥接：IHookOrchestrator → HookExecutionEvent → IEventConsumer 回调
        // 注册 handler 将 Hook 生命周期事件转发到 NDJSON 输出
        var hookOrchestrator = serviceProvider?.GetService<IHookOrchestrator>();
        if (hookOrchestrator is not null) {
            _run.HookEventHandler = evt => {
                switch (evt) {
                    case HookStartedEvent started:
                        _deps.Consumer.OnHookStarted(started.HookId, started.HookName, started.HookEvent.ToString());
                        break;
                    case HookProgressEvent progress:
                        _deps.Consumer.OnHookProgress(progress.HookId, progress.HookName, progress.HookEvent.ToString(), progress.Stdout, progress.Stderr);
                        break;
                    case HookResponseEvent response:
                        _deps.Consumer.OnHookResponse(response.HookId, response.HookName, response.HookEvent.ToString(), response.Output, response.Stdout, response.Stderr, response.ExitCode, response.Outcome.ToString());
                        break;
                }
            };
            hookOrchestrator.RegisterHookEventHandler(_run.HookEventHandler);
        }

        // TASK073 Phase 3 — RateLimit 事件桥接：IRateLimitTracker → IEventConsumer.OnRateLimit
        var rateLimitTracker = serviceProvider?.GetService<IRateLimitTracker>();
        if (rateLimitTracker is not null) {
            _run.RateLimitHandler = snapshot => {
                var status = snapshot.RequestRemaining switch {
                    <= 0 => "rejected",
                    <= 10 => "allowed_warning",
                    _ => "allowed"
                };
                long? resetsAtUnix = snapshot.RequestResetsAt.HasValue
                    ? new DateTimeOffset(snapshot.RequestResetsAt.Value).ToUnixTimeSeconds()
                    : null;
                _deps.Consumer.OnRateLimit(status, resetsAtUnix, null);
            };
            rateLimitTracker.RegisterUpdateHandler(_run.RateLimitHandler);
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
    /// 主代理步首注入 — 后台现状摘要每回合只注入一次，事件通知按步排空（ADR 0198）。
    /// </summary>
    /// <param name="history">查询实时历史。</param>
    /// <param name="notificationQueue">通知队列（null=无通知通道）。</param>
    /// <param name="ct">取消令牌。</param>
    private async Task InjectMainAgentIterationInputsAsync(
        MessageList history, IAgentNotificationQueue? notificationQueue, CancellationToken ct) {
        if (_backgroundDigest is not null && Interlocked.Exchange(ref _backgroundDigestInjected, 1) == 0) {
            var digest = await _backgroundDigest.BuildDigestAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(digest)) {
                history.AddUserMessage(digest);
                Diag.WriteLine($"[BACKGROUND-DIGEST] 主代理步首注入后台摘要 长度={digest.Length}");
            }
        }

        if (notificationQueue is null)
            return;

        // ADR 0165 — 按顶层消费者排空（null = 所有目标桶），不再按 _deps.MainAgent.UniqueId：
        // 主代理改为每查询新建后 UniqueId 每回合都变，用它做桶键会让「上一回合启动的
        // 后台 agent 完成通知」落进无人消费的桶；主代理本就是唯一的顶层消费者。
        foreach (var text in notificationQueue.DrainFormatted()) {
            history.AddUserMessage(text);
            Diag.WriteLine($"[BACKGROUND-NOTIFY] 轮内注入进入主代理历史 长度={text.Length}");
        }
    }

    /// <summary>
    /// ElicitationComplete 事件处理器 — 将 MCP 引导完成通知转发到 IEventConsumer.OnElicitationComplete
    /// </summary>
    private void OnElicitationCompleteReceived(object? sender, ElicitationCompleteEventArgs e) {
        _deps.Consumer.OnElicitationComplete(e.ClientId, e.ElicitationId);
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
        var turnSessionId = _deps.ServiceProvider?.GetService<IChatContextManager>()?.SessionId ?? _sessionId;
        using var queryScope = Core.Context.ChatQueryScope.Enter(sessionId: turnSessionId);
        // TASK137 — 本回合查询身份外泄给宿主：NDJSON/SDK 出口按它归因
        LastQueryId = queryScope.QueryId;
        // ADR 0198 — 后台摘要每回合重新注入一次（CLI 侧 controller 长生命周期，标记必须按回合复位）
        Interlocked.Exchange(ref _backgroundDigestInjected, 0);

        // 发送提醒注入 — system-reminder 形态追加到消息末尾（10 分钟冷却；斜杠命令在 EngineSession 层已分流，
        // 此处兜底判定）。CurrentInput（LLM prompt）与 AddUserMessageAsync（历史落库）同源生效。
        input = SendReminderInjector.Instance.Append(input);

        if (_deps.Consumer is IResettableEventConsumer resettable)
            resettable.Reset();

        // TASK073 Phase 2: 会话状态变更 — idle → running（在 Reset 之后调用，避免 EnsureSystemInit 被重置导致重复输出）
        _deps.Consumer.OnSessionStateChanged("running");

        // TASK135 — 本回合 hook 旁白出口：一切 hook 事件（UserPromptSubmit 走既有两条链，通道内跳过）
        // 的 systemMessage 都在这里落到用户可见的 SystemNotice；只上屏、不进 fullResponse。
        // 捕获覆盖本方法所有 return/catch 出口，回合结束后到达的后台 hook 因上下文无捕获而静默丢弃。
        using var hookNoticeCapture = HookSystemMessageChannel.BeginCapture(notice => {
            Diag.WriteLine($"[HOOK-NOTICE] {notice.Length} chars");
            _deps.Consumer.OnSystemNotice(notice);
        });

        var fullResponse = new StringBuilder();
        var thinkingContent = new StringBuilder();
        var lastModelId = (string?)null;
        var requestTimestamp = _deps.Clock.GetUtcNow();

        var apiTimeoutMs = ParseApiTimeoutMs();
        LogApiTimeoutOnce(apiTimeoutMs);
        using var timeoutCts = TimeoutHelper.CreateLinkedTimeout(cancellationToken, TimeSpan.FromMilliseconds(apiTimeoutMs));
        var timeoutToken = timeoutCts.Token;
        var hasReceivedEvent = false;
        _run.HasSubstantiveOutput = false;
        _run.LastDoneUsage = null;
        _run.LastStopReason = null;
        LastStructuredOutput = null;
        _run.TotalTurns = 0;

        try {
            if (_deps.MainAgent is not null) {
                // TASK130-A6 — 主链会话初始化：chatinit-pipeline（context-load / cost-restore /
                // config-change / session-start-hook）只在无主代理的 ChatService 回落链里被触发
                // （ChatService.InitializeCoreAsync → admin Initialize），主链上从未执行过 ——
                // 症状就是「SessionStart hook 配了也不跑」。这里按会话补一次，幂等由字段保证。
                await EnsureSessionStartHookAsync(turnSessionId, timeoutToken).ConfigureAwait(false);

                // Bug 19 根因 A 修复：startCount 基于含系统提示词的快照计数，与 GetMessageListAsync 索引空间一致
                var contextManagerForCount = _deps.ServiceProvider?.GetService<IChatContextManager>();
                var startSnapshot = contextManagerForCount is not null
                    ? await contextManagerForCount.GetMessageListAsync(timeoutToken).ConfigureAwait(false)
                    : null;
                // P2 修复：按「排除 System 后的对话消息数」记录基线 — 回合中会注入新的动态 System 消息
                //（插在列表前部），用含 System 的总数做索引会让差量起点错位，上一轮 assistant 被重复落盘。
                var startCount = startSnapshot is null ? 0 : TranscriptDeltaBuilder.ConversationCount(startSnapshot);

                var preprocess = await PreProcessMainAgentAsync(input, turnSessionId, timeoutToken).ConfigureAwait(false);
                if (preprocess.Blocked) {
                    // TASK130-A5 — UserPromptSubmit hook 阻断：与回落管道 return false 同语义（不进模型）
                    return SessionTurnResult.Error("请求被 UserPromptSubmit hook 阻止", string.Empty);
                }

                if (preprocess.PromptInjection is { Length: > 0 } injection) {
                    _deps.Consumer.OnText(injection + "\n\n");
                }
                if (preprocess.ModalityInjection is { Length: > 0 } modalityInjection) {
                    _deps.Consumer.OnText(modalityInjection + "\n");
                }

                var auditLogger = _deps.ServiceProvider?.GetService<ILogger<SessionController>>();
                auditLogger?.LogInformation("[Audit] User: {Message}", input.Length > 200 ? string.Concat(input.AsSpan(0, 200), "...") : input);

                var sw = System.Diagnostics.Stopwatch.StartNew();
                _deps.MainAgent.CurrentInput = input;
                // DSG041 批2 — 子代理事件通道：主代理路径回合级作用域（对齐 QueryLoopMiddleware 先例 —
                // 作用域覆盖 QueryEngine 工具执行段，Agent 工具中间件 Emit 的子代理事件进通道；
                // chunk 循环逐拍排空直投 ProcessEvent[批1 分流已就绪]，不经 chunk 转换层）
                var subAgentChannel = new SubAgentEventChannel();
                using (var subAgentScope = subAgentChannel.EnterScope()) {
                    await foreach (var chunk in _deps.MainAgent.ExecuteStreamAsync(timeoutToken).ConfigureAwait(false)) {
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
                    _deps.Consumer.OnTimingSummary($"Total: {sw.ElapsedMilliseconds}ms");
                }

                auditLogger?.LogInformation("[Audit] Assistant: {Chars} chars, Model={Model}", fullResponse.Length, lastModelId);

                await PostProcessMainAgentAsync(preprocess.PreprocessResult, fullResponse.ToString(), startCount, lastModelId, turnSessionId, cancellationToken).ConfigureAwait(false);
            } else {
                await foreach (var evt in _deps.ChatService.StreamWithEventsAsync(input, timeoutToken, _deps.Consumer).ConfigureAwait(false)) {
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
            TryTriggerAutoCompact(_run.LastDoneUsage);

            // 空回合防御（修复：流式超时重试后拿到空流被当成功静默返回 — TUI 傻等无消息无错误）：
            // 无文本 + 无思考 + 无工具调用 = 全空产出，判 Error 带诱导（重试提示）；
            // 工具回合/思考回合文本空属合法半产出（onToolEnd/onThinking 已独立消费），不误判。
            // 例外：finish_reason=stop 表示流正常结束，空内容是合法 API 响应（模型可返回空），返回 Success。
            if (LastResponse.Length == 0 && thinkingContent.Length == 0 && !_run.HasSubstantiveOutput) {
                // Bug 29 修复：超时令牌已取消 + 空产出 = 超时（TaskCanceledException 在 LLM 层被吞没返回空流，
                // 未传播到 catch(OperationCanceledException)，需在此兜底判定超时）
                if (timeoutCts.IsCancellationRequested)
                    return SessionTurnResult.Timeout(apiTimeoutMs);
                // finish_reason=stop/end_turn 表示流正常结束，空内容是合法 API 响应（模型可返回空），返回 Success。
                if (_run.LastStopReason is "stop" or "end_turn" or "stop_sequence")
                    return SessionTurnResult.Success(LastResponse, requestTimestamp);
                var emptyMsg = _run.LastStopReason switch {
                    "content_filter" => "模型回复被安全过滤（content_filter）。请调整请求内容后重试，或切换模型/供应商。",
                    "max_tokens" => "模型回复因达到最大 token 限制被截断（length）。请增大 max_tokens 或精简请求后重试。",
                    _ => "模型返回空回复（无文本/思考/工具产出）。可能为请求过大超时或供应商响应异常，请重试或切换模型/供应商。"
                };
                return SessionTurnResult.Error(emptyMsg, partialResponse: string.Empty);
            }

            // TASK073 Phase 4 — 文件持久化事件：回合结束后通知 SDK 消费方 transcript 已落盘
            // 对齐基准侧 print.ts:2256-2272 — 回合结束后触发 system/files_persisted 事件
            _deps.Consumer.OnFilesPersisted(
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

            var crashStore = _deps.ServiceProvider?.GetService<ICrashSnapshotStore>();
            if (crashStore is not null && ex is not OperationCanceledException) {
                try {
                    crashStore.Add(new CrashSnapshot(
                        fenceName: "MainAgent",
                        severity: CrashSeverity.Error,
                        exception: ex,
                        executionContext: new CrashExecutionContext { SessionId = turnSessionId }));
                } catch (Exception snapshotEx) {
                    _deps.ServiceProvider?.GetService<ILogger<SessionController>>()?.LogWarning(snapshotEx, "[SessionController] 崩溃快照保存失败");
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
            _deps.Consumer.OnSessionStateChanged("idle");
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
            _run.TotalTurns = chunk.TotalTurns;
        _run.LastCostUsd = chunk.CostUsd;
        if (chunk.ExecutionTimeMs is { } apiMs)
            _run.LastApiDurationMs = apiMs;
        if (!string.IsNullOrEmpty(chunk.StopReason))
            _run.LastStopReason = chunk.StopReason;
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
            _run.HasSubstantiveOutput = true;
            return null;
        }

        evt.Switch(
            onText: content => {
                if (content.Length > 0) fullResponse.Append(content);
                _deps.Consumer.OnText(content);
            },
            onThinking: thinking => {
                // TASK069 #18 — 脱敏思考块无文本，单独通知（UI 渲染 "✻ Thinking…" 存根）
                if (evt.IsRedacted) {
                    _deps.Consumer.OnThinkingRedacted();
                    return;
                }

                if (thinking.Length > 0) thinkingContent.Append(thinking);
                _deps.Consumer.OnThinking(thinking);
            },
            onToolStart: (toolName, callId, arguments) => {
                _run.HasSubstantiveOutput = true;
                _deps.Consumer.OnToolStart(toolName, callId, arguments);
            },
            onToolEnd: (toolName, resultText, callId, isToolError, structuredPatch) => {
                _deps.Consumer.OnToolEnd(toolName, resultText, callId, isToolError, structuredPatch, evt.ToolErrorCode);
                _run.TurnToolCalls.Add((toolName, callId));
                RecordToolCallForTurnDiff(toolName, resultText, structuredPatch);
            },
            onToolProgress: (toolName, progressType, progressMessage) => {
                _deps.Consumer.OnToolProgress(toolName, progressType, progressMessage, evt.ElapsedTimeMs);
            },
            onLoopDetected: (triggerCount, loopStartIndex, repeatedPattern) => {
                _deps.Consumer.OnLoopDetected(triggerCount, loopStartIndex, repeatedPattern);
            },
            onTimingSummary: summary => {
                _deps.Consumer.OnTimingSummary(summary);
            },
            onDone: (usage, mid) => {
                modelId = mid;
                _run.TotalTurns++;
                _deps.Consumer.OnDone(usage, mid, evt.StopReason);
                EmitContextUsage(usage);
                if (usage is { PromptTokens: > 0 })
                    _run.LastDoneUsage = usage;
                _run.LastStopReason = evt.StopReason;
                if (_run.TurnToolCalls.Count > 0) {
                    var summary = string.Join(", ", _run.TurnToolCalls.Select(tc => tc.ToolName));
                    var toolUseIds = new List<string>();
                    foreach (var tc in _run.TurnToolCalls) {
                        if (tc.CallId is not null)
                            toolUseIds.Add(tc.CallId);
                    }
                    _deps.Consumer.OnToolUseSummary(summary, toolUseIds.Count > 0 ? toolUseIds : null);
                    _run.TurnToolCalls.Clear();
                }
            },
            // TASK130-A5 — SystemNotice 旁白：只上屏，不进 fullResponse（否则污染上下文历史）。
            // 此前未传该回调 → Switch 静默丢弃，hook systemMessage 即便产出也到不了用户。
            onSystemNotice: notice => _deps.Consumer.OnSystemNotice(notice));
        return modelId;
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
